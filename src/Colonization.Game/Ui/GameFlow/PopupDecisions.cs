using Colonization.Game.Logic.Game;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>A question the suspended logic waits on: <see cref="Message"/> answered with a 1-based choice.</summary>
public sealed record AskRequest(GameMessage Message);

/// <summary>A modal message the suspended logic waits on: the UI shows the queued messages, then resumes it.</summary>
public sealed record ShowRequest(GameMessage Message);

/// <summary>A text entry the suspended logic waits on (FUN_0001bb76); <see cref="Proposed"/> is the default text.</summary>
public sealed record EnterRequest(GameMessage Message, string Proposed);

/// <summary>
/// <see cref="IGameDecisions"/> for the interactive hosts: inside a <see cref="LogicFiber"/> job every question
/// suspends the logic until the UI has shown the GameENG popup and the player answered it. Questions asked outside
/// a job (a screen calling the logic directly) get the headless answers of <see cref="AutoDecisions"/>.
/// The messages already answered here are remembered so the presenter does not show them a second time when they
/// come out of <see cref="GameSession.DrainEvents"/>.
/// </summary>
public sealed class PopupDecisions(LogicFiber fiber) : IGameDecisions
{
    private readonly AutoDecisions _fallback = new();
    private readonly HashSet<GameMessage> _answered = new(ReferenceEqualityComparer.Instance);
    private readonly Lock _lock = new();

    public int Ask(GameMessage message)
    {
        Remember(message);
        if (!fiber.OnFiber) return _fallback.Ask(message);
        return fiber.Suspend(new AskRequest(message)) is int a ? a : 0;
    }

    public string Enter(GameMessage message, string proposed)
    {
        Remember(message);
        if (!fiber.OnFiber) return _fallback.Enter(message, proposed);
        return fiber.Suspend(new EnterRequest(message, proposed)) as string ?? "";
    }

    public void Show(GameMessage message)
    {
        if (fiber.OnFiber) fiber.Suspend(new ShowRequest(message));
    }

    /// <summary>True (once) for a message that was already shown as a question or text entry.</summary>
    public bool WasAnswered(GameMessage message)
    {
        lock (_lock) return _answered.Remove(message);
    }

    private void Remember(GameMessage message)
    {
        lock (_lock) _answered.Add(message);
    }
}
