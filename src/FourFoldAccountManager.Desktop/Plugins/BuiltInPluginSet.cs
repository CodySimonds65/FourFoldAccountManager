using FourFoldAccountManager.Core.Data;
using FourFoldAccountManager.Desktop.Services;

namespace FourFoldAccountManager.Desktop.Plugins;

// The built-in plugins, with typed references for MainWindow and the list the sidebar hosts.
public sealed class BuiltInPluginSet
{
    public BuiltInPluginSet(TimerCoordinator timer, LocalDataPaths paths)
    {
        Timer = new TimerPlugin(timer);
        Arena = new ArenaPlugin(paths);
        Quests = new QuestPlugin(paths);
        All = Array.AsReadOnly<IFourFoldPlugin>([XpTracker, Stats, XpCalc, Timer, Arena, Quests]);
    }

    public XpTrackerPlugin XpTracker { get; } = new();

    public StatsPlugin Stats { get; } = new();

    public XpCalcPlugin XpCalc { get; } = new();

    public TimerPlugin Timer { get; }

    public ArenaPlugin Arena { get; }

    public QuestPlugin Quests { get; }

    public IReadOnlyList<IFourFoldPlugin> All { get; }
}
