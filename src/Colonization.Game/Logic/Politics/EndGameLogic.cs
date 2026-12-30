using Colonization.Game.State;

namespace Colonization.Game.Logic.Politics;

/// <summary>Outcome of <see cref="EndGameLogic.CheckEnd"/>.</summary>
public enum EndCheckResult
{
    /// <summary>Nothing ended the game.</summary>
    Continue,
    /// <summary>LOSENOCOLONIES or LOSING1..3: the game is over.</summary>
    Lost,
    /// <summary>WINNING: independence won; final scoring follows (<see cref="PoliticsContext.ScoringPending"/>).</summary>
    Won,
    /// <summary>RETIRING / RETIRING2: scored and the SCORED question asked.</summary>
    Retired,
}

/// <summary>End-of-turn checks FUN_0003fad0 (hunk79) and the scoring step of FUN_00038e1e (hunk64).</summary>
public sealed class EndGameLogic
{
    /// <summary>0x6FE / 0x730: SOONRETIRING years (before / after declaring).</summary>
    public const int WarnRetireYear = 1790, WarnRetireYearDeclared = 1840;

    /// <summary>0x708 / 0x73A: RETIRING years (before / after declaring).</summary>
    public const int RetireYear = 1800, RetireYearDeclared = 1850;

    private readonly PoliticsContext _c;
    private readonly ScoreLogic _score;
    private readonly KingLogic _king;

    public EndGameLogic(PoliticsContext context)
    {
        _c = context;
        _score = new ScoreLogic(context);
        _king = new KingLogic(context);
    }

    /// <summary>
    /// FUN_0003fad0. Words49E[0] is the "game running" flag; it is cleared when the game ends and set
    /// again when the player answers "Keep playing anyway" to SCORED.
    /// <list type="number">
    /// <item>Stats are refreshed (FUN_00027d44 for the REF when declared and the player) and the player's
    /// colony count 0x806A8 recounted.</item>
    /// <item>From 1600, no colonies and not declared: LOSENOCOLONIES (STRING0 difficulty title, STRING1
    /// leader), final score unless already scored; lost.</item>
    /// <item>Declared and not yet won: if the REF holds no colony (or flag 0x20) and has fewer than 8
    /// regulars/cavalry/artillery in the New World and RF[0] + (RF[1]≠0) + (RF[3]≠0) &lt; 4 (or flag 0x20):
    /// WINNING (STRING0 leader, STRING1 country), flag 8, final score and 0x77D50 set. Otherwise the
    /// player's ports (colony flag 0x40), colonies and the REF's share p = (R+1)·100/(R+1+H+1) of the
    /// 0x806B0 counter decide LOSING1..3 (no port, p &gt; 89, no colony) or WARN1..3 (&lt; 3 ports,
    /// p &gt; 79, &lt; 3 colonies).</item>
    /// <item>Not declared: for every AI nation not yet independent, v = min(0x806B4[n]·rebel%/100, 100)
    /// against t = (4 − difficulty)·10 + 40: OTHERMIGHT when v ≥ t − 20 and v rose above nation
    /// +0x1A, OTHERLESS when v fell more than 5 below it; v ≥ t grants independence (OTHERGRANTED, country
    /// renamed from @INDEPENDENT, flag 4, peace (0x40 set, 0xBB cleared) with all others).</item>
    /// <item>Not yet scored: SOONRETIRING0/1 in Spring 1790 (not declared) / 1840; RETIRING (1800, not
    /// declared) or RETIRING2 (1850) with STRING2 = the player's largest colony, then the final score.</item>
    /// <item>Tail (0x4038c): if the game stopped and was not lost, Word47E = 1 when won, SCORED is asked
    /// (2 = keep playing) and flag 0x10 set.</item>
    /// </list>
    /// </summary>
    public EndCheckResult CheckEnd()
    {
        var g = _c.Game;
        var h = _c.Header;
        var human = _c.HumanNation;
        var declared = _c.Declared;
        var lost = false;
        var result = EndCheckResult.Continue;

        if (declared) _c.Host.RecomputeNationStats(_c, _c.RefNation);
        _c.Host.RecomputeNationStats(_c, human);
        var colonies = (byte)g.Colonies.Count(c => (int)c.Owner == human);
        g.Reports.ColoniesPerNation[human] = colonies;

        if (h.Year >= CalendarLogic.TwoSeasonYear && colonies == 0 && !declared)
        {
            _c.Show(new PoliticsEvent("LOSENOCOLONIES", human)
                .S(0, _c.DifficultyTitle).S(1, _c.LeaderName(human)));
            if (!_c.HasFlag(GameFlagBits.Scored)) _score.FinalScore();
            h.Words49E[0] = 0;
            lost = true;
            result = EndCheckResult.Lost;
        }
        else
        {
            if (declared && !_c.HasFlag(GameFlagBits.Won))
            {
                var r = DeclaredChecks();
                if (r == EndCheckResult.Won) return r;
                if (r == EndCheckResult.Lost)
                {
                    lost = true;
                    result = r;
                    goto Tail;
                }
            }
            if (!_c.Declared) OtherNations();
            if (!_c.HasFlag(GameFlagBits.Scored) && Retirement()) result = EndCheckResult.Retired;
        }

        Tail:
        if (h.Words49E[0] == 0)
        {
            if (!lost)
            {
                if (_c.HasFlag(GameFlagBits.Won)) h.Word47E = 1;
                if (AskScored() == 2) h.Words49E[0] = 1;
            }
            _c.SetFlag(GameFlagBits.Scored);
        }
        return result;
    }

    /// <summary>
    /// FUN_00038e1e at 0x390a0: when 0x77D50 is set (independence won), the final score is recorded, the
    /// game stopped (Words49E[0] = 0, Word47E = 1) and SCORED asked; "Keep playing anyway" (2) restarts it.
    /// Flag 0x10 is set either way.
    /// </summary>
    /// <returns>True when the game goes on.</returns>
    public bool RunPendingScoring()
    {
        if (!_c.ScoringPending) return _c.Header.Words49E[0] != 0;
        var h = _c.Header;
        _score.FinalScore();
        h.Words49E[0] = 0;
        h.Word47E = 1;
        if (AskScored() == 2) h.Words49E[0] = 1;
        _c.SetFlag(GameFlagBits.Scored);
        _c.ScoringPending = false;
        return h.Words49E[0] != 0;
    }

    private int AskScored()
    {
        var e = new PoliticsEvent("SCORED", _c.HumanNation) { OptionsKey = "SCORED" };
        return _c.Ask(e);
    }

    private EndCheckResult DeclaredChecks()
    {
        var g = _c.Game;
        var h = _c.Header;
        var human = _c.HumanNation;
        var refNation = _c.RefNation;
        var forceWin = _c.HasFlag(GameFlagBits.ForceWin);

        if ((refNation is >= 0 and < 4 && g.Reports.ColoniesPerNation[refNation] == 0) || forceWin)
        {
            var troops = g.Units.Count(u => PoliticsContext.Owner(u) == refNation &&
                                             u.Type is UnitType.Regular or UnitType.Cavalry or UnitType.Artillery);
            var rf = h.RoyalForce;
            var left = (rf[1] != 0 ? 1 : 0) + (rf[3] != 0 ? 1 : 0) + rf[0];
            if ((troops < 8 || forceWin) && (left < 4 || forceWin))
            {
                _c.Show(new PoliticsEvent("WINNING", human)
                    .S(0, _c.LeaderName(human)).S(1, _c.CountryName(human)));
                _c.SetFlag(GameFlagBits.Won);
                _score.FinalScore();
                _c.ScoringPending = true;
                return EndCheckResult.Won;
            }
        }

        var ports = g.Colonies.Count(c => (int)c.Owner == human && (c.Flags & 0x40) != 0);
        var warn = ports < 3 ? 1 : 0;
        var lose = ports == 0 ? 1 : 0;
        var refShare = refNation is >= 0 and < 4 ? g.Reports.PerNation806AC[1][refNation] : 0;
        var share = g.Reports.PerNation806AC[1][human];
        var pct = (short)((refShare + 1) * 100) / (short)(refShare + 1 + share + 1);
        if (pct > 79) warn = 3;
        if (pct > 89) lose = 3;
        var colonies = g.Reports.ColoniesPerNation[human];
        if (colonies < 3) warn = 2;
        if (colonies == 0) lose = 2;

        if (lose != 0)
        {
            _c.Show(new PoliticsEvent("LOSING" + lose, human)
                .S(0, _c.CountryName(human)).S(1, _c.LeaderName(human))
                .S(2, _c.NationCountry(_c.InterventionNation, 0)));
            if (!_c.HasFlag(GameFlagBits.Scored)) _score.FinalScore();
            h.Words49E[0] = 0;
            return EndCheckResult.Lost;
        }
        if (warn != 0)
        {
            _c.Show(new PoliticsEvent("WARN" + warn, human)
                .S(0, _c.CountryName(human)).N(0, ports).N(1, colonies).N(2, pct));
        }
        return EndCheckResult.Continue;
    }

    private void OtherNations()
    {
        var g = _c.Game;
        var threshold = (4 - _c.Difficulty) * 10 + 40;
        for (var n = 0; n < 4; n++)
        {
            if (g.Players[n].Control == PlayerControl.Human) continue;
            var nation = g.Nations[n];
            if ((nation.Flags & 4) != 0) continue;
            var supporters = (short)(g.Reports.PerNation806AC[2][n] * nation.RebelPercent) / 100;
            var v = Math.Min(supporters, 100);
            if (v < threshold)
            {
                if (v >= threshold - 20 && v > nation.Bytes1A[0])
                {
                    _c.Show(OtherEvent("OTHERMIGHT", n, v, threshold));
                    nation.Bytes1A[0] = (byte)v;
                }
                if (v < nation.Bytes1A[0] - 5)
                {
                    _c.Show(OtherEvent("OTHERLESS", n, v, threshold));
                    nation.Bytes1A[0] = (byte)v;
                }
            }
            else
            {
                var player = g.Players[n];
                var e = new PoliticsEvent("OTHERGRANTED", n)
                    .S(0, _c.NationCountry(n, 0)).S(1, player.CountryName).S(2, player.LeaderName);
                var name = n < _c.Rules.Nations.Count ? _c.Rules.Nations[n].IndependentName : "";
                if (name.Length > 0) player.CountryName = name.Length > 23 ? name[..23] : name;
                e.S(3, player.CountryName);
                _c.Show(e);
                nation.Flags |= 4;
                for (var m = 0; m < 4; m++)
                {
                    if (m == n) continue;
                    _king.SetRelationBits(n, m, RelationBits.Peace);
                    _king.ClearRelationBits(n, m, 0xBB);
                }
            }
        }
    }

    private PoliticsEvent OtherEvent(string key, int n, int v, int threshold) =>
        new PoliticsEvent(key, n)
            .S(0, _c.NationCountry(n, 0)).S(1, _c.NationAdjective(n))
            .N(0, v).N(1, _c.Game.Reports.PerNation806AC[2][n]).N(2, threshold);

    private bool Retirement()
    {
        var g = _c.Game;
        var h = _c.Header;
        var human = _c.HumanNation;
        var declared = _c.Declared;
        if (h.Season == Season.Spring &&
            ((h.Year == WarnRetireYear && !declared) || h.Year == WarnRetireYearDeclared))
        {
            _c.Show(new PoliticsEvent("SOONRETIRING" + (h.Year != WarnRetireYear ? 1 : 0), human)
                .S(0, _c.DifficultyTitle).S(1, _c.LeaderName(human)));
        }
        if (!((h.Year == RetireYear && !declared) || h.Year == RetireYearDeclared)) return false;

        // 0x402c8: the largest colony (ties go to the later one); colony 0 when the player has none.
        var best = 0;
        var pop = 0;
        for (var i = 0; i < g.Colonies.Count; i++)
        {
            var c = g.Colonies[i];
            if ((int)c.Owner == human && c.Population >= pop)
            {
                pop = c.Population;
                best = i;
            }
        }
        var estate = best < g.Colonies.Count ? g.Colonies[best].Name : "";
        _c.Show(new PoliticsEvent(declared ? "RETIRING2" : "RETIRING", human)
            .S(0, _c.DifficultyTitle).S(1, _c.LeaderName(human)).S(2, estate));
        _score.FinalScore();
        h.Words49E[0] = 0;
        return true;
    }
}
