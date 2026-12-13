using FourFoldAccountManager.Core.Models;

namespace FourFoldAccountManager.Core.Calculation;

// A null area follows the account's live location. A pinned area always plans from the entrance.
public sealed record FightOptions(string? AreaId = null, int Players = 1, bool DoubleXp = false);

public sealed record AccountFightOptions(Guid AccountId, FightOptions Options);

public static class FightPreferences
{
    public static FightOptions Get(PanelSettings settings, Guid accountId) =>
        settings.XpFightOptions.FirstOrDefault(entry => entry.AccountId == accountId)?.Options ?? new();

    public static PanelSettings WithOptions(PanelSettings settings, Guid accountId, FightOptions options)
    {
        if (accountId == Guid.Empty) throw new ArgumentException("An account ID is required.", nameof(accountId));
        return settings with
        {
            XpFightOptions = Normalize(settings.XpFightOptions
                .Where(entry => entry.AccountId != accountId)
                .Append(new AccountFightOptions(accountId, options)))
        };
    }

    public static IReadOnlyList<AccountFightOptions> Normalize(IEnumerable<AccountFightOptions>? entries) =>
        (entries ?? []).Where(entry =>
                entry is { Options.Players: >= 1 and <= 5 } && entry.AccountId != Guid.Empty &&
                (entry.Options.AreaId is null || FightCatalog.Find(entry.Options.AreaId)?.Id == entry.Options.AreaId))
            .DistinctBy(entry => entry.AccountId).ToArray();
}
