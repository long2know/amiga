namespace Colonization.Game.Logic.Ai;

/// <summary>
/// hunk83 0x45BF0..0x45F38: the goal tables. Goals (0x81EAC, 64 per nation) are sorted by falling priority and
/// rebuilt every turn; persistent goals (0x822AC, 16 per nation) survive turns; needs (0x8251E, 16) are the
/// current nation's colony requests sorted by falling priority.
/// </summary>
public static class AiGoals
{
    /// <summary>hunk83_start(n, slot): frees a goal.</summary>
    public static void Free(AiState s, int n, int slot)
    {
        s.Goals[n][slot].Kind = -1;
        s.Goals[n][slot].Priority = 0;
    }

    /// <summary>FUN_00045c14(n, kind, x, y, radius): frees the persistent goals of a kind within a distance.</summary>
    public static void ClearPersistentNear(AiState s, int n, int kind, int x, int y, int radius)
    {
        var p = s.Persistent[n];
        for (int i = 0; i < AiState.PersistentSlots; i++)
        {
            if (p[i].Kind != (sbyte)kind) continue;
            if (AiContext.Distance(x, y, p[i].X, p[i].Y) <= radius)
            {
                p[i].Kind = -1;
                p[i].Priority = 0;
            }
        }
    }

    /// <summary>FUN_00045d3c(n, x, y, kind): highest priority of a goal on the tile (0 if none).</summary>
    public static int PriorityAt(AiState s, int n, int x, int y, int kind)
    {
        int best = 0;
        foreach (var g in s.Goals[n])
            if (g.X == (sbyte)x && g.Y == (sbyte)y && g.Kind == (sbyte)kind && (sbyte)best <= g.Priority) best = g.Priority;
        return best;
    }

    /// <summary>FUN_00045d9a(n, x, y, kind, priority): inserts a goal (FUN_00045c78 shifts the tail down).</summary>
    public static void Add(AiState s, int n, int x, int y, int kind, int priority) =>
        Insert(s.Goals[n], x, y, kind, priority);

    /// <summary>FUN_00045e36(n, x, y, kind, priority): inserts a persistent goal (FUN_00045cc0 shifts).</summary>
    public static void AddPersistent(AiState s, int n, int x, int y, int kind, int priority) =>
        Insert(s.Persistent[n], x, y, kind, priority);

    private static void Insert(AiState.Goal[] table, int x, int y, int kind, int priority)
    {
        sbyte pr = (sbyte)priority;
        foreach (var g in table)
            if (g.X == (sbyte)x && g.Y == (sbyte)y && g.Kind == (sbyte)kind && g.Priority >= pr) return;
        int i = 0;
        while (pr <= table[i].Priority && table[i].Kind != -1)
            if (++i >= table.Length) return;
        for (int k = table.Length - 2; k >= i; k--) table[k + 1] = table[k];
        table[i] = new AiState.Goal { X = (sbyte)x, Y = (sbyte)y, Kind = (sbyte)kind, Priority = pr };
    }

    /// <summary>FUN_00045ed2(colony, priority, a, b): inserts a colony need (FUN_00045d08 shifts).</summary>
    public static void AddNeed(AiState s, int colony, int priority, int a, int b)
    {
        var t = s.Needs;
        int i = 0;
        while ((short)priority <= t[i].Priority && t[i].Colony >= 0)
            if (++i >= AiState.NeedSlots) return;
        for (int k = AiState.NeedSlots - 2; k >= i; k--) t[k + 1] = t[k];
        t[i] = new AiState.Need { Colony = (short)colony, Priority = (short)priority, A = (byte)a, B = (byte)b };
    }

    /// <summary>FUN_00045f1e: clears the needs.</summary>
    public static void ClearNeeds(AiState s)
    {
        for (int i = 0; i < AiState.NeedSlots; i++) s.Needs[i].Colony = -1;
    }

    /// <summary>FUN_00045f38(n): frees all goals, then copies the persistent ones in.</summary>
    public static void Rebuild(AiState s, int n)
    {
        for (int i = 0; i < AiState.GoalSlots; i++) Free(s, n, i);
        foreach (var p in s.Persistent[n])
            if (p.Kind >= 0) Add(s, n, p.X, p.Y, p.Kind, p.Priority);
    }
}
