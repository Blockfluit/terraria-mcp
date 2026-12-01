using LlmPlayer.Control;
using LlmPlayer.Core.Tasks;
using Terraria;

namespace LlmPlayer.Tasks;

/// <summary>
/// Stand still for N seconds. Reflexes treat it like idle (auto-defend and quick-heal keep running). The deadline is
/// in game ticks from the start, so time spent defending counts toward it. The result says what happened meanwhile:
/// life lost (decreases only), potions quick-heal used, and life at the end, so the LLM sees a dangerous wait at once.
/// </summary>
public sealed class WaitTask : IGameTask<GameCtx>
{
    public const float MaxSeconds = 60f;

    private readonly uint _end;
    private readonly int _potionsAtStart;
    private int _lastLife = -1, _damage;

    public string Name => "wait";
    public string? Reason { get; private set; }
    public string? Progress { get; private set; }
    public object? Result { get; private set; }

    public WaitTask(float seconds)
    {
        _end = Main.GameUpdateCount + (uint)Math.Ceiling(Math.Clamp(seconds, 0f, MaxSeconds) * 60f);
        _potionsAtStart = Reflexes.PotionsUsed;
    }

    /// <summary>The wait's time is up. <see cref="TaskHost"/> also ends an expired wait while auto-defend owns the
    /// controls (a paused task isn't ticked): from a bunker with windows the defence fires nonstop, and a 30 s wait ran
    /// 630 game s and more without returning (engine 193-pirates-bunker-bot-built).</summary>
    public bool Expired => Main.GameUpdateCount >= _end;

    public GameTaskStatus Tick(GameCtx ctx)
    {
        Observe(Main.LocalPlayer);
        long left = (long)_end - Main.GameUpdateCount;
        if (left <= 0)
        {
            // No control reset here: an expired wait may be ended in a tick whose controls a reflex owns.
            Progress = "done";
            return GameTaskStatus.Succeeded;
        }
        ControlState.Pending = default;
        Progress = $"{left / 60.0:0.0} s left" + (_damage > 0 ? $", took {_damage} damage" : "");
        return GameTaskStatus.Running;
    }

    private void Observe(Player p)
    {
        if (_lastLife >= 0 && p.statLife < _lastLife) _damage += _lastLife - p.statLife;
        _lastLife = p.statLife;
        Result = new { DamageTaken = _damage, PotionsUsed = Reflexes.PotionsUsed - _potionsAtStart, Life = p.statLife,
            LifeMax = p.statLifeMax2 };
    }

    public void OnCancel(GameCtx ctx)
    {
        ControlState.Pending = default;
        Observe(Main.LocalPlayer);
    }
}
