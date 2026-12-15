namespace FourFoldAccountManager.Core.Models;

// Persisted by number in settings.json; keep existing values stable when adding kinds.
public enum OverlayAddOnKind
{
    Xp = 0,
    Timer = 1,
    Stats = 2,
    XpCalc = 3,
    // A community plugin's card; OverlayCardPlacement.PluginCard says which.
    Plugin = 4,
    Quests = 5
}
