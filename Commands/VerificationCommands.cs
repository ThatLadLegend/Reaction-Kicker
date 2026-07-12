using Disqord;
using Disqord.Bot.Commands;
using Disqord.Bot.Commands.Application;
using Disqord.Gateway;
using Qmmands;
using ZodiacBot.Services;

namespace ZodiacBot.Commands;

/// <summary>/verification — operational commands accessible to moderators+.</summary>
[SlashGroup("verification")]
public class VerificationCommands : DiscordApplicationGuildModuleBase
{
    private readonly DataService         _data;
    private readonly VerificationService _verification;
    private readonly LoggingService      _logging;

    public VerificationCommands(DataService data, VerificationService verification, LoggingService logging)
    {
        _data         = data;
        _verification = verification;
        _logging      = logging;
    }

    // ── /verification stats ───────────────────────────────────────────────

    [SlashCommand("stats")]
    [Description("Show how many server members have verified vs total.")]
    public IResult Stats()
    {
        var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
        if (!result.IsAllowed)
            return Response(CommandHelper.PermissionDenied(
                Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

        var cfg = _data.GetGuildConfig(Context.GuildId);
        if (cfg == null || !cfg.Enabled)
            return Response(CommandHelper.Ephemeral(
                "Verification is not configured or enabled for this server."));

        int totalMembers = 0;
        int verifiedCount = 0;
        int bypassedCount = 0;
        int unverifiedCount = 0;

        if (Bot.GetGuild(Context.GuildId) is IGatewayGuild g)
        {
            foreach (var member in g.GetMembers().Values)
            {
                if (member.IsBot) continue;

                totalMembers++;
                if (_data.IsBypassed(Context.GuildId, member))
                {
                    bypassedCount++;
                }
                else if (_data.IsVerified(Context.GuildId, member.Id))
                {
                    verifiedCount++;
                }
                else
                {
                    unverifiedCount++;
                }
            }
        }

        var pct = totalMembers > 0
            ? $" ({verifiedCount * 100 / totalMembers}%)"
            : string.Empty;

        var totalDisplay = totalMembers == 0 ? "*(cache unavailable)*" : totalMembers.ToString();

        var embed = new LocalEmbed()
            .WithTitle("Verification Stats")
            .WithColor(new Color(0x5865F2))
            .WithTimestamp(DateTimeOffset.UtcNow)
            .WithFooter("Zodiac's Helper • Verification System")
            .AddField("Verified Members", $"{verifiedCount}{pct}", true)
            .AddField("Bypassed Members", $"{bypassedCount}", true)
            .AddField("Unverified Members", $"{unverifiedCount}", true)
            .AddField("Total Members",    totalDisplay,             true)
            .AddField("System Status",    cfg.Enabled ? "✅ Active" : "🔴 Disabled", true);

        _ = _logging.LogAsync(Bot, "verification.stats.executed",
            LoggingService.BuildEmbed("Stats Command Executed", $"{Context.Author.Mention} ran `/verification stats`.", Color.Blue)
                .AddField("Verified", verifiedCount.ToString(), true)
                .AddField("Unverified", unverifiedCount.ToString(), true));

        return Response(CommandHelper.EphemeralEmbed(embed));
    }

    // ── /verification simulate-join ───────────────────────────────────────

    [SlashCommand("simulate-join")]
    [Description("Dev/testing: starts the real verification timer for any member as if they just joined.")]
    public IResult SimulateJoin(
        [Description("The member to simulate the join for (defaults to you).")] IMember? member = null,
        [Description("Override the timeout in seconds (uses server config if omitted).")] int? timeoutSeconds = null)
    {
        var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
        if (!result.IsAllowed)
            return Response(CommandHelper.PermissionDenied(
                Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

        var cfg = _data.GetGuildConfig(Context.GuildId);
        if (cfg == null)
            return Response(CommandHelper.Ephemeral(
                "No verification configuration exists for this server yet."));

        var target = member ?? Context.Author;

        // Validate the custom timeout if provided
        if (timeoutSeconds.HasValue && timeoutSeconds.Value < 1)
            return Response(CommandHelper.Ephemeral("Timeout override must be at least 1 second."));

        // How long the simulated timer will run
        var totalSeconds = timeoutSeconds ?? (cfg.TimeoutSeconds + cfg.GracePeriodSeconds);
        var delay        = TimeSpan.FromSeconds(totalSeconds);

        // Un-mark as verified so the timer isn't short-circuited on fire
        _data.UnmarkVerified(Context.GuildId, target.Id);

        // Start the actual verification timer — this is the real code path, not a mock
        _verification.StartVerificationTimer(Context.GuildId, target.Id, cfg, delay, CancellationToken.None);

        var actionDesc = cfg.FailureAction switch
        {
            Models.FailureAction.Kick       => "🔨 **kicked**",
            Models.FailureAction.AssignRole => cfg.FailureRoleId != 0
                                                ? $"assigned role <@&{cfg.FailureRoleId}>"
                                                : "⚠️ AssignRole set but no failure role configured",
            Models.FailureAction.LogOnly    => "📋 logged only (no Discord action)",
            _                               => cfg.FailureAction.ToString()
        };

        var embed = new LocalEmbed()
            .WithTitle("🧪 Simulate Join Started")
            .WithColor(new Color(0xFEE75C))
            .WithTimestamp(DateTimeOffset.UtcNow)
            .WithFooter("Zodiac's Helper • Test Mode")
            .WithDescription(
                $"The real verification timer has started for {target.Mention}.\n\n" +
                $"If they don't click **Verify** within **{totalSeconds}s** they will be {actionDesc}.\n\n" +
                $"**To test failure:** wait for the timer to expire.\n" +
                $"**To test success:** have them click the Verify button in <#{cfg.VerificationChannelId}>.\n" +
                $"**To abort cleanly:** `/verification cancel-timer`.")
            .AddField("Target",         target.Mention,              true)
            .AddField("Timer",          $"{totalSeconds}s",          true)
            .AddField("Failure Action", cfg.FailureAction.ToString(), true);

        return Response(CommandHelper.EphemeralEmbed(embed));
    }

    // ── /verification cancel-timer ────────────────────────────────────────

    [SlashCommand("cancel-timer")]
    [Description("Dev/testing: cancels a running verification timer without applying the failure action.")]
    public IResult CancelTimer(
        [Description("The member whose timer to cancel (defaults to you).")] IMember? member = null)
    {
        var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
        if (!result.IsAllowed)
            return Response(CommandHelper.PermissionDenied(
                Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

        var target = member ?? Context.Author;

        _verification.CancelTimer(Context.GuildId, target.Id);

        _ = _logging.LogAsync(Bot, "verification.member.cancelled",
            LoggingService.BuildEmbed("Verification Timer Cancelled", $"{Context.Author.Mention} cancelled the timer for {target.Mention}.", Color.Orange)
                .AddField("Target", target.Mention, true));

        return Response(CommandHelper.Ephemeral(
            $"⏹ Cancelled verification timer for {target.Mention}. No action was applied."));
    }
}
