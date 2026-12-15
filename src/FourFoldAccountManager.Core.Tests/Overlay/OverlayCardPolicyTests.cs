using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Overlay;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Overlay;

public sealed class OverlayCardPolicyTests
{
    private static readonly OverlayBounds First = new(0.1, 0.1, 0.2, 0.1);
    private static readonly OverlayBounds Second = new(0.5, 0.5, 0.2, 0.1);

    [Fact]
    public void CatalogRegistersEveryAddOnInPanelOrder()
    {
        Assert.Equal(
            [OverlayAddOnKind.Xp, OverlayAddOnKind.Stats, OverlayAddOnKind.XpCalc, OverlayAddOnKind.Quests, OverlayAddOnKind.Timer],
            OverlayAddOnCatalog.All.Select(d => d.Kind));
        Assert.Equal((0, 1, 2, 3),
            ((int)OverlayAddOnKind.Xp, (int)OverlayAddOnKind.Timer, (int)OverlayAddOnKind.Stats, (int)OverlayAddOnKind.XpCalc));

        var expected = new (OverlayAddOnKind Kind, OverlayAddOnScope Scope, string Name, double W, double H, double MinW, double MinH)[]
        {
            (OverlayAddOnKind.Xp, OverlayAddOnScope.Account, "XP/hr", 200, 52, 144, 40),
            (OverlayAddOnKind.Stats, OverlayAddOnScope.Account, "Stats", 260, 220, 180, 150),
            (OverlayAddOnKind.XpCalc, OverlayAddOnScope.Account, "XP calc", 220, 56, 150, 40),
            (OverlayAddOnKind.Quests, OverlayAddOnScope.Account, "Quest helper", 288, 236, 186, 112),
            (OverlayAddOnKind.Timer, OverlayAddOnScope.Global, "Timer", 220, 60, 150, 44)
        };
        foreach (var entry in expected)
        {
            Assert.True(OverlayAddOnCatalog.TryGet(entry.Kind, out var definition));
            Assert.Equal((entry.Scope, entry.Name, entry.W, entry.H, entry.MinW, entry.MinH),
                (definition.Scope, definition.DisplayName, definition.DefaultWidth, definition.DefaultHeight,
                    definition.MinimumWidth, definition.MinimumHeight));
        }

        Assert.False(OverlayAddOnCatalog.TryGet((OverlayAddOnKind)99, out _));
        Assert.Equal(-1, OverlayAddOnCatalog.IndexOf((OverlayAddOnKind)99));
    }

    [Fact]
    public void NormalizeDropsUnknownKindsScopeMismatchesNullsAndDuplicates()
    {
        var accountId = Guid.NewGuid();
        var kept = new OverlayCardPlacement(OverlayAddOnKind.Xp, accountId, true, First);

        var result = OverlayCardPolicy.Normalize(
        [
            null,
            kept,
            kept with { Enabled = false, Bounds = Second },
            new OverlayCardPlacement((OverlayAddOnKind)99, accountId, true, First),
            new OverlayCardPlacement(OverlayAddOnKind.Xp, null, true, First),
            new OverlayCardPlacement(OverlayAddOnKind.Xp, Guid.Empty, true, First)
        ], legacyXpBounds: null);

        Assert.Equal([kept], result);
    }

    [Fact]
    public void NormalizeMigratesLegacyXpBoundsAsEnabledCardsWithoutOverridingExistingOnes()
    {
        var existing = Guid.NewGuid();
        var migrated = Guid.NewGuid();
        var invalid = Guid.NewGuid();
        var current = new OverlayCardPlacement(OverlayAddOnKind.Xp, existing, false, Second);

        var result = OverlayCardPolicy.Normalize([current], new Dictionary<Guid, OverlayBounds>
        {
            [existing] = First,
            [migrated] = First,
            [invalid] = new OverlayBounds(0.9, 0, 0.5, 0.5),
            [Guid.Empty] = First
        });

        Assert.Equal(
        [
            current,
            new OverlayCardPlacement(OverlayAddOnKind.Xp, migrated, true, First),
            new OverlayCardPlacement(OverlayAddOnKind.Xp, invalid, true, null)
        ], result);
    }

    [Fact]
    public void RemoveAccountDropsOnlyThatAccountsCards()
    {
        var removed = Guid.NewGuid();
        var kept = new OverlayCardPlacement(OverlayAddOnKind.Xp, Guid.NewGuid(), true, First);

        var result = OverlayCardPolicy.RemoveAccount(
            [new OverlayCardPlacement(OverlayAddOnKind.Xp, removed, true, Second), kept], removed);

        Assert.Equal([kept], result);
    }

    [Fact]
    public void MovingACardBetweenTheGameAndFloatingKeepsOnePlaceAndBothPositions()
    {
        var floatingSpot = new FloatingCardBounds(-1500, 120, 200, 52);
        var key = new OverlayCardKey(OverlayAddOnKind.Xp, Guid.NewGuid());
        var timerKey = new OverlayCardKey(OverlayAddOnKind.Timer, null);
        var overGame = OverlayCardPolicy.WithBounds(PanelSettings.Default, key, First);
        var floating = OverlayCardPolicy.WithFloating(
            OverlayCardPolicy.WithFloatingBounds(OverlayCardPolicy.WithFloating(overGame, key, true), key, floatingSpot),
            timerKey, true);

        var floatingCard = OverlayCardPolicy.Get(floating, key)!;
        Assert.True(floatingCard.Enabled);
        Assert.True(floatingCard.IsFloating);
        Assert.Equal(First, floatingCard.Bounds);
        Assert.Equal(floatingSpot, floatingCard.FloatingBounds);

        // Switching it on over the game moves it back, keeping both positions.
        var backOverGame = OverlayCardPolicy.Get(OverlayCardPolicy.WithEnabled(floating, key, true), key)!;
        Assert.True(backOverGame.Enabled);
        Assert.False(backOverGame.IsFloating);
        Assert.Equal(First, backOverGame.Bounds);
        Assert.Equal(floatingSpot, backOverGame.FloatingBounds);

        // Unticking it in the floating checklist switches it off everywhere.
        var off = OverlayCardPolicy.Get(OverlayCardPolicy.WithFloating(floating, key, false), key)!;
        Assert.False(off.Enabled);
        Assert.False(off.IsFloating);
        Assert.Equal(floatingSpot, off.FloatingBounds);

        // Leaving Floating cards mode returns every floating card over the game, still switched on.
        var returned = OverlayCardPolicy.ReturnFloatingCardsToGame(floating);
        Assert.All(returned.OverlayCards, card => Assert.False(card.IsFloating));
        var returnedCard = OverlayCardPolicy.Get(returned, key)!;
        Assert.True(returnedCard.Enabled);
        Assert.Equal(First, returnedCard.Bounds);
        Assert.Equal(floatingSpot, returnedCard.FloatingBounds);
        Assert.True(OverlayCardPolicy.Get(returned, timerKey)!.Enabled);
    }

    [Fact]
    public void TwoCardsFromOnePluginAreKeptApartThroughALoad()
    {
        var one = new OverlayCardKey(OverlayAddOnKind.Plugin, null, "cody.goal-tracker/one");
        var two = new OverlayCardKey(OverlayAddOnKind.Plugin, null, "cody.goal-tracker/two");

        var settings = OverlayCardPolicy.WithEnabled(PanelSettings.Default, one, true);
        settings = OverlayCardPolicy.WithBounds(settings, two, Second);
        var loaded = OverlayCardPolicy.Normalize(settings.OverlayCards, null);

        Assert.Equal(["cody.goal-tracker/one", "cody.goal-tracker/two"], loaded.Select(card => card.PluginCard));
    }
}
