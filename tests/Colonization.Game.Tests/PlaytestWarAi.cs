using System.Text;
using Colonization.Game.Logic.Game;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Xunit.Abstractions;

namespace Colonization.Game.Tests;

/// <summary>
/// Long AI playtests: a passive human, the computer powers and the tribes play for many turns on the America map
/// and on generated maps. Set PLAYTEST_LONG=1 for the full 250-turn runs of every nation on both map kinds.
/// </summary>
public class PlaytestWarAi
{
    private readonly ITestOutputHelper _out;

    public PlaytestWarAi(ITestOutputHelper output) => _out = output;

    private static bool Long => Environment.GetEnvironmentVariable("PLAYTEST_LONG") == "1";

    public static IEnumerable<object[]> Runs()
    {
        foreach (bool america in new[] { true, false })
            for (int n = 0; n < 4; n++)
                yield return [america, n];
    }

    [AiUiDataTheory]
    [MemberData(nameof(Runs))]
    public void ComputerPowersPlayForHundredsOfTurns(bool america, int nation)
    {
        if (!Long && !(america && nation == 1) && !(!america && nation == 2)) return;
        int turns = Long ? 260 : 120;
        var (state, rules, names) = PlaytestWar.NewGame(america, (Nation)nation, (ushort)(100 + nation));
        var timed = new TimedComputer();
        var s = PlaytestWar.Session(state, rules, names, computer: timed);
        var log = new StringBuilder();
        var wars = new HashSet<(int, int)>();
        int maxColonies = 0;
        var founded = new bool[4];
        var nativeTime = new List<double>();
        void PerTurn()
        {
            var h = state.Header;
            for (int a = 0; a < 4; a++)
                for (int b = a + 1; b < 4; b++)
                    if ((state.Nations[a].Relations[b] & 0x60) == 0x20) wars.Add((a, b));
            maxColonies = Math.Max(maxColonies, state.Colonies.Count);
            foreach (var c in state.Colonies) founded[(int)c.Owner] = true;
            if (h.Turn % 20 == 0)
            {
                var line = new StringBuilder($"turn {h.Turn} {h.Year} {h.Season}:");
                for (int n = 0; n < 4; n++)
                    line.Append($" [{n} {state.Players[n].Control} col {state.Colonies.Count(c => (int)c.Owner == n)}" +
                                $" pop {state.Colonies.Where(c => (int)c.Owner == n).Sum(c => (int)c.Population)}" +
                                $" units {state.Units.Count(u => (u.NationByte & 0x0F) == n)} gold {state.Nations[n].Gold}" +
                                $" rel {string.Join("/", Enumerable.Range(0, 4).Select(o => state.Nations[n].Relations[o].ToString("X2")))}]");
                line.Append($" villages {state.Settlements.Count}");
                log.AppendLine(line.ToString());
            }
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int played = PlaytestWar.PlayPassive(s, turns, new Random(nation), PerTurn);
        var total = sw.Elapsed;
        var worst = timed.Samples.OrderByDescending(x => x.Ms).Take(5).ToList();
        log.AppendLine($"played {played} turns in {total.TotalSeconds:F1}s; AI turns {timed.Samples.Count}, " +
                       $"avg {timed.Samples.Average(x => x.Ms):F1} ms, worst {string.Join(", ", worst.Select(w => $"t{w.Turn}/n{w.Nation} {w.Ms:F0}ms"))}");
        log.AppendLine($"wars seen: {string.Join(" ", wars)}; max colonies {maxColonies}; game over {s.Phase == Logic.Turn.TurnPhase.GameOver}");
        _out.WriteLine(log.ToString());
        string dir = Path.Combine(Path.GetDirectoryName(UiData.ArchivePath!)!, "artifacts", "playtest-war");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"ai-{(america ? "america" : "gen")}-{nation}.txt"), log.ToString());

        Assert.True(played >= turns || s.Phase == Logic.Turn.TurnPhase.GameOver, $"only {played} turns");
        Assert.All(timed.Samples.Skip(5), x => Assert.True(x.Ms < 1000, $"AI turn {x.Turn} nation {x.Nation} took {x.Ms:F0} ms"));
        // Every computer power settles at some point (a power may later be conquered in a war).
        for (int n = 0; n < 4; n++)
            if (n != nation) Assert.True(founded[n], $"nation {n} never founded a colony");
        Assert.True(state.Colonies.Count(c => (int)c.Owner != nation) >= 6, "the computer powers barely expand");
    }
}
