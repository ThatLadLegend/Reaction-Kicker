using Disqord;
using Disqord.Bot.Hosting;
using Disqord.Gateway;
using Disqord.Rest;
using Microsoft.Extensions.Logging;
using ZodiacBot.Models;

namespace ZodiacBot.Services;

/// <summary>
/// Core verification service.
///
/// WHY BUTTONS, NOT REACTIONS:
/// Buttons are the correct choice for this system because:
///   1. They are interaction-based — we receive an event with the user's identity, guild, and message.
///      Reactions require polling or message caching to determine which message was reacted to.
///   2. They survive bot restarts — the custom_id on the component is durable; reactions require the
///      bot to have cached or re-fetched the message to know which one to watch.
///   3. They are unambiguous — a single button click is one clear interaction. Reactions can be
///      removed, cleared, or added by others, creating race conditions.
///   4. They support ephemeral responses — we can privately confirm verification without polluting chat.
///
/// This service:
///   - Listens for MemberJoined events and starts per-member countdown tasks.
///   - Listens for InteractionReceived (button) events and cancels the countdown on verify.
///   - Is restart-safe: on startup it re-evaluates existing members against the verified set and
///     starts new timers only for members who joined within the timeout window.
///   - Uses CancellationTokenSource per member to safely cancel timers on verification.
/// </summary>
public class VerificationService : DiscordBotService
{
    /// <summary>The custom_id embedded in every verification button.</summary>
    public const string VerifyButtonCustomId = "zodiac:verify";

    private readonly DataService   _data;
    private readonly LoggingService _logging;

    // Key: (guildId, memberId) → CTS that, when cancelled, aborts the timeout task.
    private readonly Dictionary<(ulong, ulong), CancellationTokenSource> _pendingTimers = new();
    private readonly object _lock = new();

    public VerificationService(DataService data, LoggingService logging)
    {
        _data    = data;
        _logging = logging;
    }

    // ── Startup sync ──────────────────────────────────────────────────────

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Bot.WaitUntilReadyAsync(stoppingToken);
            Logger.LogInformation("VerificationService ready. Scanning for pending members.");
            await ReSyncPendingMembersAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            Logger.LogInformation("VerificationService is stopping.");
        }
    }

    /// <summary>
    /// On restart, scan every guild with verification enabled.
    /// For each unverified member whose joined_at is within the timeout window, start a fresh timer
    /// for the remaining time. Members who already exceeded the window get processed immediately.
    /// </summary>
    private Task ReSyncPendingMembersAsync(CancellationToken stoppingToken)
    {
        foreach (var (guildId, cfg) in GetEnabledGuildConfigs())
        {
            if (Bot.GetGuild(guildId) is not IGatewayGuild guild)
                continue;

            var now           = DateTimeOffset.UtcNow;
            var totalSeconds  = cfg.TimeoutSeconds + cfg.GracePeriodSeconds;
            var verifiedSet   = _data.GetVerifiedMembers(guildId).ToHashSet();

            foreach (var member in guild.GetMembers().Values)
            {
                if (member.IsBot) continue;
                if (verifiedSet.Contains(member.Id)) continue;
                
                if (_data.IsBypassed(guildId, member))
                {
                    Logger.LogDebug("Re-sync: Member {MemberId} in guild {GuildId} is bypassed. Skipping.", member.Id, guildId);
                    continue;
                }

                var joinedAt = member.JoinedAt;
                if (!joinedAt.HasValue) continue;

                var elapsed   = (now - joinedAt.Value).TotalSeconds;
                var remaining = totalSeconds - elapsed;

                if (remaining <= 0)
                {
                    // Already over deadline — apply failure action immediately
                    Logger.LogInformation(
                        "Re-sync: Member {MemberId} in guild {GuildId} already exceeded timeout. Applying failure action.",
                        member.Id, guildId);
                    _ = Task.Run(() => ApplyFailureActionAsync(guildId, member.Id, cfg), stoppingToken);
                }
                else
                {
                    // Still within window — start timer for remaining time
                    Logger.LogInformation(
                        "Re-sync: Starting {Remaining:F0}s timer for member {MemberId} in guild {GuildId}.",
                        remaining, member.Id, guildId);
                    StartVerificationTimer(guildId, member.Id, cfg, TimeSpan.FromSeconds(remaining), stoppingToken);
                }
            }
        }

        return Task.CompletedTask;
    }

    // ── Member joined ─────────────────────────────────────────────────────

    protected override ValueTask OnMemberJoined(MemberJoinedEventArgs e)
    {
        var cfg = _data.GetGuildConfig(e.GuildId);
        if (cfg == null || !cfg.Enabled) return ValueTask.CompletedTask;

        var member = Bot.GetGuild(e.GuildId)?.GetMember(e.MemberId);
        if (member == null || member.IsBot) return ValueTask.CompletedTask;

        if (_data.IsBypassed(e.GuildId, member))
        {
            Logger.LogInformation("Member {MemberId} joined guild {GuildId} but is bypassed. Skipping verification.", e.MemberId, e.GuildId);
            
            _ = _logging.LogAsync(Bot, "verification.member.bypassed",
                LoggingService.BuildEmbed(
                    "Member Bypassed Verification",
                    $"{member.Mention} joined but bypassed verification due to admin status or a bypass role.",
                    Color.Teal)
                .AddField("Member ID", e.MemberId.ToString(), true)
                .AddField("Guild ID", e.GuildId.ToString(), true));
                
            return ValueTask.CompletedTask;
        }

        Logger.LogInformation("Member {MemberId} joined guild {GuildId}. Starting verification timer ({Seconds}s).",
            e.MemberId, e.GuildId, cfg.TimeoutSeconds + cfg.GracePeriodSeconds);

        _ = _logging.LogAsync(Bot, "verification.member.joined",
            LoggingService.BuildEmbed(
                "Member Joined — Verification Pending",
                $"<@{e.MemberId}> joined. They have **{cfg.TimeoutSeconds + cfg.GracePeriodSeconds}s** to verify.",
                new Color(0x5865F2))
            .AddField("Member ID", e.MemberId.ToString(), true)
            .AddField("Guild",     e.GuildId.ToString(),  true));

        StartVerificationTimer(e.GuildId, e.MemberId, cfg,
            TimeSpan.FromSeconds(cfg.TimeoutSeconds + cfg.GracePeriodSeconds),
            CancellationToken.None);

        return ValueTask.CompletedTask;
    }

    // ── Button interaction ────────────────────────────────────────────────

    protected override async ValueTask OnInteractionReceived(InteractionReceivedEventArgs e)
    {
        if (e.Interaction is not IComponentInteraction { CustomId: VerifyButtonCustomId } interaction)
            return;

        if (interaction.GuildId is not { } guildId)
            return;

        var memberId = interaction.AuthorId;
        var cfg      = _data.GetGuildConfig(guildId);
        if (cfg == null || !cfg.Enabled)
        {
            // Still acknowledge so Discord doesn't show "interaction failed"
            await interaction.Response().SendMessageAsync(
                new LocalInteractionMessageResponse()
                    .WithContent("Verification is not currently active.")
                    .WithIsEphemeral());
            return;
        }

        // Cancel the running timer for this member
        bool wasAlreadyVerified = _data.IsVerified(guildId, memberId);
        CancelTimer(guildId, memberId);
        _data.MarkVerified(guildId, memberId);

        // Optionally grant the verified role
        if (cfg.VerifiedRoleId != 0)
        {
            try
            {
                await Bot.GrantRoleAsync(guildId, memberId, cfg.VerifiedRoleId,
                    new DefaultRestRequestOptions { Reason = "Zodiac verification passed" });
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex,
                    "Failed to grant verified role {RoleId} to member {MemberId} in guild {GuildId}",
                    cfg.VerifiedRoleId, memberId, guildId);
                    
                _ = _logging.LogAsync(Bot, "admin.perms.failed",
                    LoggingService.BuildEmbed(
                        "Permission Failure: Verified Role",
                        $"Failed to grant verified role <@&{cfg.VerifiedRoleId}> to <@{memberId}>.\nCheck if the bot's role is higher in the hierarchy.",
                        Color.Red)
                    .AddField("Member ID", memberId.ToString(), true)
                    .AddField("Role ID", cfg.VerifiedRoleId.ToString(), true));
            }
        }

        Logger.LogInformation("Member {MemberId} verified in guild {GuildId}.", memberId, guildId);

        _ = _logging.LogAsync(Bot, "verification.member.verified",
            LoggingService.BuildEmbed(
                "Member Verified ✅",
                $"<@{memberId}> clicked the verify button and passed verification.",
                Color.Green)
            .AddField("Member ID",        memberId.ToString(), true)
            .AddField("Already Verified", wasAlreadyVerified.ToString(), true));

        // Acknowledge with an ephemeral success message
        await interaction.Response().SendMessageAsync(
            new LocalInteractionMessageResponse()
                .WithContent("✅ You have been verified! Welcome to the server.")
                .WithIsEphemeral());
    }

    // ── Timer management ──────────────────────────────────────────────────

    /// <summary>
    /// Starts (or replaces) a verification deadline timer for a member.
    /// If the member verifies before the timer fires the CTS is cancelled and the task exits cleanly.
    /// </summary>
    public void StartVerificationTimer(
        ulong guildId,
        ulong memberId,
        GuildVerificationConfig cfg,
        TimeSpan delay,
        CancellationToken serviceStopping)
    {
        var cts = new CancellationTokenSource();

        lock (_lock)
        {
            // Cancel any existing timer for this member (e.g. duplicate join events)
            if (_pendingTimers.TryGetValue((guildId, memberId), out var existing))
            {
                existing.Cancel();
                existing.Dispose();
            }
            _pendingTimers[(guildId, memberId)] = cts;
        }

        var combined = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, serviceStopping);

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, combined.Token);

                // Timer fired — check if member verified during the delay
                if (_data.IsVerified(guildId, memberId))
                {
                    Logger.LogDebug(
                        "Timer fired for {MemberId} in {GuildId} but they already verified. No action.",
                        memberId, guildId);
                    return;
                }

                Logger.LogInformation(
                    "Verification timeout for member {MemberId} in guild {GuildId}. Applying failure action.",
                    memberId, guildId);

                await ApplyFailureActionAsync(guildId, memberId, cfg);
            }
            catch (OperationCanceledException)
            {
                Logger.LogDebug("Verification timer cancelled for member {MemberId} in guild {GuildId}.",
                    memberId, guildId);
            }
            finally
            {
                combined.Dispose();
                lock (_lock)
                {
                    if (_pendingTimers.TryGetValue((guildId, memberId), out var stored) && stored == cts)
                        _pendingTimers.Remove((guildId, memberId));
                }
                cts.Dispose();
            }
        }, combined.Token);
    }

    /// <summary>Cancels a pending timer without applying the failure action.</summary>
    public void CancelTimer(ulong guildId, ulong memberId)
    {
        lock (_lock)
        {
            if (_pendingTimers.TryGetValue((guildId, memberId), out var cts))
            {
                cts.Cancel();
                cts.Dispose();
                _pendingTimers.Remove((guildId, memberId));
            }
        }
    }

    // ── Failure action ────────────────────────────────────────────────────

    private async Task ApplyFailureActionAsync(ulong guildId, ulong memberId, GuildVerificationConfig cfg)
    {
        // Log timeout regardless of action
        _ = _logging.LogAsync(Bot, "verification.member.timeout",
            LoggingService.BuildEmbed(
                "Verification Timeout ⏰",
                $"<@{memberId}> did not verify within the time limit.",
                Color.Yellow)
            .AddField("Action",    cfg.FailureAction.ToString(), true)
            .AddField("Guild ID",  guildId.ToString(),           true)
            .AddField("Member ID", memberId.ToString(),          true));

        switch (cfg.FailureAction)
        {
            case FailureAction.Kick:
                await KickMemberAsync(guildId, memberId);
                break;

            case FailureAction.AssignRole:
                await AssignFailureRoleAsync(guildId, memberId, cfg.FailureRoleId);
                break;

            case FailureAction.LogOnly:
            default:
                Logger.LogInformation(
                    "Failure action LogOnly for member {MemberId} in guild {GuildId}. No Discord action taken.",
                    memberId, guildId);
                break;
        }
    }

    private async Task KickMemberAsync(ulong guildId, ulong memberId)
    {
        try
        {
            await Bot.KickMemberAsync(guildId, memberId,
                new DefaultRestRequestOptions { Reason = "Failed to verify within the required time (Zodiac Helper)" });

            Logger.LogInformation("Kicked unverified member {MemberId} from guild {GuildId}.", memberId, guildId);

            _ = _logging.LogAsync(Bot, "verification.member.kicked",
                LoggingService.BuildEmbed(
                    "Member Kicked 🔨",
                    $"<@{memberId}> was kicked for failing to verify.",
                    Color.Red)
                .AddField("Member ID", memberId.ToString(), true)
                .AddField("Guild ID",  guildId.ToString(),  true));
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex,
                "Failed to kick member {MemberId} from guild {GuildId}", memberId, guildId);
                
            _ = _logging.LogAsync(Bot, "admin.perms.failed",
                LoggingService.BuildEmbed(
                    "Permission Failure: Kick",
                    $"Failed to kick <@{memberId}> for verification timeout.\nCheck if their highest role is above the bot's.",
                    Color.Red)
                .AddField("Member ID", memberId.ToString(), true));
        }
    }

    private async Task AssignFailureRoleAsync(ulong guildId, ulong memberId, ulong roleId)
    {
        if (roleId == 0)
        {
            Logger.LogWarning(
                "FailureAction is AssignRole but no FailureRoleId is configured for guild {GuildId}. Falling back to LogOnly.",
                guildId);
            return;
        }

        try
        {
            await Bot.GrantRoleAsync(guildId, memberId, roleId,
                new DefaultRestRequestOptions { Reason = "Failed to verify within the required time (Zodiac Helper)" });

            Logger.LogInformation(
                "Assigned failure role {RoleId} to member {MemberId} in guild {GuildId}.", roleId, memberId, guildId);

            _ = _logging.LogAsync(Bot, "verification.member.role-assigned",
                LoggingService.BuildEmbed(
                    "Failure Role Assigned",
                    $"<@{memberId}> was not verified — assigned failure role <@&{roleId}>.",
                    Color.Orange)
                .AddField("Member ID", memberId.ToString(), true)
                .AddField("Role ID",   roleId.ToString(),   true));
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex,
                "Failed to assign failure role {RoleId} to member {MemberId} in guild {GuildId}",
                roleId, memberId, guildId);
                
            _ = _logging.LogAsync(Bot, "admin.perms.failed",
                LoggingService.BuildEmbed(
                    "Permission Failure: Failure Role",
                    $"Failed to assign failure role <@&{roleId}> to <@{memberId}>.\nCheck if the bot's role is higher in the hierarchy.",
                    Color.Red)
                .AddField("Member ID", memberId.ToString(), true)
                .AddField("Role ID", roleId.ToString(), true));
        }
    }

    // ── Embed management ──────────────────────────────────────────────────

    /// <summary>
    /// Sends (or replaces) the verification button embed in the configured channel.
    /// Called by setup commands after channel configuration changes.
    /// </summary>
    public async Task RefreshVerificationEmbedAsync(ulong guildId)
    {
        var cfg = _data.GetGuildConfig(guildId);
        if (cfg == null || cfg.VerificationChannelId == 0)
            return;

        var embed = new LocalEmbed()
            .WithTitle("✅ Server Verification")
            .WithDescription(
                "Welcome! To gain access to the server, please click the **Verify** button below.\n\n" +
                $"You must verify within **{FormatTime(cfg.TimeoutSeconds + cfg.GracePeriodSeconds)}**.")
            .WithColor(new Color(0x57F287))
            .WithTimestamp(DateTimeOffset.UtcNow)
            .WithFooter("Zodiac's Helper • Verification System");

        var button = new LocalButtonComponent()
            .WithCustomId(VerifyButtonCustomId)
            .WithLabel("Verify ✅")
            .WithStyle(LocalButtonComponentStyle.Success);

        var message = new LocalMessage()
            .AddEmbed(embed)
            .WithComponents(new LocalRowComponent().WithComponents(button));

        try
        {
            // If there is already a verification message, try to delete it first
            if (cfg.VerificationMessageId != 0)
            {
                try
                {
                    await Bot.DeleteMessageAsync(cfg.VerificationChannelId, cfg.VerificationMessageId);
                }
                catch
                {
                    // Message already gone — proceed
                }
            }

            var sent = await Bot.SendMessageAsync(cfg.VerificationChannelId, message);
            cfg.VerificationMessageId = sent.Id;
            _data.SaveGuildConfig(guildId, cfg);

            Logger.LogInformation(
                "Verification embed sent to channel {ChannelId} (message {MessageId}) in guild {GuildId}.",
                cfg.VerificationChannelId, sent.Id, guildId);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex,
                "Failed to send verification embed to channel {ChannelId} in guild {GuildId}",
                cfg.VerificationChannelId, guildId);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private IEnumerable<(ulong GuildId, GuildVerificationConfig Config)> GetEnabledGuildConfigs()
    {
        // Iterate persisted guild configs — avoids dependency on the specific Disqord
        // cache enumeration API. Only yields guilds with verification enabled.
        foreach (var (guildId, cfg) in _data.GetAllGuildConfigs())
        {
            if (cfg.Enabled)
                yield return (guildId, cfg);
        }
    }

    internal static string FormatTime(int totalSeconds)
    {
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.TotalMinutes < 1) return $"{totalSeconds}s";
        if (ts.TotalHours   < 1) return $"{(int)ts.TotalMinutes}m {ts.Seconds}s";
        return $"{(int)ts.TotalHours}h {ts.Minutes}m";
    }
}
