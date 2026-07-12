namespace ZodiacBot.Models;

/// <summary>
/// What the bot does when a member fails to verify in time.
/// </summary>
public enum FailureAction
{
    /// <summary>Write a log entry only — no Discord action taken.</summary>
    LogOnly,

    /// <summary>Kick the member from the guild.</summary>
    Kick,

    /// <summary>Assign a role to the member (see <see cref="GuildVerificationConfig.FailureRoleId"/>).</summary>
    AssignRole
}

/// <summary>
/// All per-guild verification settings stored in <see cref="BotData.GuildConfigs"/>.
/// </summary>
public class GuildVerificationConfig
{
    // ── Toggle ────────────────────────────────────────────────────────────

    /// <summary>Whether the verification system is currently active.</summary>
    public bool Enabled { get; set; } = false;

    // ── Channel + Message ─────────────────────────────────────────────────

    /// <summary>
    /// The channel ID where the verification button embed was posted.
    /// 0 means no embed has been sent yet.
    /// </summary>
    public ulong VerificationChannelId { get; set; } = 0;

    /// <summary>
    /// The ID of the pinned verification message containing the button.
    /// 0 means no message exists yet.
    /// </summary>
    public ulong VerificationMessageId { get; set; } = 0;

    // ── Timing ────────────────────────────────────────────────────────────

    /// <summary>
    /// Seconds after joining before the member must verify.
    /// Default: 300 (5 minutes).
    /// </summary>
    public int TimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Additional seconds added to <see cref="TimeoutSeconds"/> as a grace period.
    /// During this window the failure action is NOT applied yet.
    /// Default: 0 (no extra grace).
    /// </summary>
    public int GracePeriodSeconds { get; set; } = 0;

    // ── Failure Behaviour ─────────────────────────────────────────────────

    /// <summary>Action to execute when a member fails to verify in time.</summary>
    public FailureAction FailureAction { get; set; } = FailureAction.Kick;

    /// <summary>
    /// Role ID to assign when <see cref="FailureAction"/> == <see cref="FailureAction.AssignRole"/>.
    /// 0 means no role configured.
    /// </summary>
    public ulong FailureRoleId { get; set; } = 0;

    /// <summary>
    /// Optional role ID to assign on successful verification.
    /// 0 means no verification role.
    /// </summary>
    public ulong VerifiedRoleId { get; set; } = 0;

    // ── Bypass ────────────────────────────────────────────────────────────

    /// <summary>
    /// Roles that bypass the verification system completely.
    /// </summary>
    public List<ulong> BypassRoleIds { get; set; } = new();
}
