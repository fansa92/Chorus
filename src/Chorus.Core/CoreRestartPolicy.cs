namespace Chorus.Core;

/// <summary>
/// 核心异常退出后的自动重启策略：退避重试、次数上限、稳定运行后清零。
/// 纯逻辑、不碰进程，方便单测；AppRunner 只负责按策略调度。
/// </summary>
public sealed class CoreRestartPolicy
{
    /// <summary>连续自动重启上限；超过就停下等用户处理，避免坏配置无限循环拉起。</summary>
    public const int MaxAttempts = 3;

    /// <summary>稳定运行超过这个时长后，下一次异常退出重新从第一次重试算。</summary>
    public static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan[] Backoffs =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
    ];

    private int _attempts;
    private DateTimeOffset? _startedAt;

    public int Attempts => _attempts;

    /// <summary>核心成功拉起时调用，记录启动时刻。</summary>
    public void OnStarted(DateTimeOffset now) => _startedAt = now;

    /// <summary>用户手动启动/停止时清零，手动操作不该被之前的失败次数影响。</summary>
    public void Reset()
    {
        _attempts = 0;
        _startedAt = null;
    }

    /// <summary>
    /// 核心异常退出时询问是否自动重启。返回 true 时 <paramref name="delay"/> 是重启前等待，
    /// <paramref name="attempt"/> 是第几次重试（从 1 起）。
    /// </summary>
    public bool TryScheduleRestart(DateTimeOffset now, out TimeSpan delay, out int attempt)
    {
        if (_startedAt is { } started && now - started >= StableAfter)
            _attempts = 0;
        _startedAt = null;

        if (_attempts >= MaxAttempts)
        {
            delay = TimeSpan.Zero;
            attempt = _attempts;
            return false;
        }

        delay = Backoffs[_attempts];
        _attempts++;
        attempt = _attempts;
        return true;
    }
}
