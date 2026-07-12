using Disqord;
using Disqord.Bot.Commands;
using Disqord.Bot.Commands.Application;
using Qmmands;
using ZodiacBot.Models;
using ZodiacBot.Services;

namespace ZodiacBot.Commands;

/// <summary>/config — verification system configuration.</summary>
[SlashGroup("config")]
public class ConfigCommands : DiscordApplicationGuildModuleBase
{
    [SlashGroup("verification")]
    public class VerificationSubGroup : DiscordApplicationGuildModuleBase
    {
        private readonly DataService         _data;
        private readonly LoggingService      _logging;
        private readonly VerificationService _verification;

        public VerificationSubGroup(DataService data, LoggingService logging, VerificationService verification)
        {
            _data         = data;
            _logging      = logging;
            _verification = verification;
        }

        // ── /config verification set-channel ─────────────────────────────

        [SlashCommand("set-channel")]
        [Description("Set the channel where the verification button embed will be posted.")]
        public async Task<IResult> SetChannel(
            [Description("The text channel to post the verification message in.")] IChannel channel)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);
            cfg.VerificationChannelId = channel.Id;
            _data.SaveGuildConfig(Context.GuildId, cfg);

            _ = _logging.LogAsync(Bot, "verification.config.updated",
                LoggingService.BuildEmbed("Verification Channel Set",
                    $"Verification channel set to <#{channel.Id}>.", Color.Teal)
                    .AddField("Updated By", Context.Author.Mention, true));

            // Re-send the embed to the new channel
            await _verification.RefreshVerificationEmbedAsync(Context.GuildId);

            return Response(CommandHelper.Ephemeral(
                $"Verification embed posted in <#{channel.Id}>."));
        }

        // ── /config verification set-timeout ─────────────────────────────

        [SlashCommand("set-timeout")]
        [Description("Set the number of seconds a new member has to verify before action is taken.")]
        public IResult SetTimeout(
            [Description("Timeout in seconds (e.g. 300 = 5 minutes). Minimum: 30.")] int seconds)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            if (seconds < 30)
                return Response(CommandHelper.Ephemeral("Timeout must be at least 30 seconds."));
            if (seconds > 86400)
                return Response(CommandHelper.Ephemeral("Timeout cannot exceed 86400 seconds (24 hours)."));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);
            cfg.TimeoutSeconds = seconds;
            _data.SaveGuildConfig(Context.GuildId, cfg);

            _ = _logging.LogAsync(Bot, "verification.config.updated",
                LoggingService.BuildEmbed("Verification Timeout Updated",
                    $"Timeout set to **{seconds}s** ({VerificationService.FormatTime(seconds)}).", Color.Teal)
                    .AddField("Updated By", Context.Author.Mention, true));

            return Response(CommandHelper.Ephemeral($"Verification timeout set to **{seconds}s** ({VerificationService.FormatTime(seconds)})."));
        }

        // ── /config verification set-grace ───────────────────────────────

        [SlashCommand("set-grace")]
        [Description("Set an extra grace period in seconds added on top of the timeout before action is taken.")]
        public IResult SetGrace(
            [Description("Grace period in seconds (0 = no grace period).")] int seconds)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            if (seconds < 0)
                return Response(CommandHelper.Ephemeral("Grace period cannot be negative."));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);
            cfg.GracePeriodSeconds = seconds;
            _data.SaveGuildConfig(Context.GuildId, cfg);

            _ = _logging.LogAsync(Bot, "verification.config.updated",
                LoggingService.BuildEmbed("Grace Period Updated",
                    $"Grace period set to **{seconds}s**.", Color.Teal)
                    .AddField("Updated By", Context.Author.Mention, true));

            return Response(CommandHelper.Ephemeral($"Grace period set to **{seconds}s**."));
        }

        // ── /config verification set-action ──────────────────────────────

        [SlashCommand("set-action")]
        [Description("Set what happens to a member who fails to verify in time.")]
        public IResult SetAction(
            [Description("The failure action to apply.")]
            [Choice("Kick the member",               "Kick")]
            [Choice("Assign a role",                 "AssignRole")]
            [Choice("Log only (no Discord action)",  "LogOnly")]
            string action)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            if (!Enum.TryParse<FailureAction>(action, out var failureAction))
                return Response(CommandHelper.Ephemeral($"Unknown action `{action}`."));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);
            cfg.FailureAction = failureAction;
            _data.SaveGuildConfig(Context.GuildId, cfg);

            _ = _logging.LogAsync(Bot, "verification.config.updated",
                LoggingService.BuildEmbed("Failure Action Updated",
                    $"Failure action set to **{failureAction}**.", Color.Teal)
                    .AddField("Updated By", Context.Author.Mention, true));

            var note = failureAction switch
            {
                FailureAction.AssignRole =>
                    "\n> ⚠️ Remember to set the failure role with `/config verification set-role`.",

                FailureAction.LogOnly when !HasLogChannelConfigured() =>
                    "\n> ⚠️ **No log channel is configured.** Events will only appear in the console.\n" +
                    "> Run `/admin logs set verification.member.timeout #channel` (or `all`) so timeouts are actually recorded.",

                _ => string.Empty
            };

            return Response(CommandHelper.Ephemeral($"Failure action set to **{failureAction}**.{note}"));
        }

        // ── /config verification set-role ────────────────────────────────

        [SlashCommand("set-role")]
        [Description("Configure roles used by the verification system.")]
        public IResult SetRole(
            [Description("Which role slot to configure.")]
            [Choice("Role assigned to verified members",    "verified")]
            [Choice("Role assigned on verification failure", "failure")]
            string slot,
            [Description("The Discord role to assign.")] IRole role)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);

            string slotLabel;
            if (slot == "verified")
            {
                cfg.VerifiedRoleId = role.Id;
                slotLabel = "Verified";
            }
            else if (slot == "failure")
            {
                cfg.FailureRoleId = role.Id;
                slotLabel = "Failure";
            }
            else
            {
                return Response(CommandHelper.Ephemeral($"Unknown role slot `{slot}`."));
            }

            _data.SaveGuildConfig(Context.GuildId, cfg);

            _ = _logging.LogAsync(Bot, "verification.config.updated",
                LoggingService.BuildEmbed($"{slotLabel} Role Set",
                    $"{slotLabel} role set to {role.Mention}.", Color.Teal)
                    .AddField("Updated By", Context.Author.Mention, true));

            return Response(CommandHelper.Ephemeral($"{slotLabel} role set to {role.Mention}."));
        }

        // ── /config verification add-bypass-role ─────────────────────────

        [SlashCommand("add-bypass-role")]
        [Description("Add a role that will completely bypass the verification system.")]
        public IResult AddBypassRole(
            [Description("The Discord role to exempt from verification.")] IRole role)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);
            if (cfg.BypassRoleIds.Contains(role.Id))
                return Response(CommandHelper.Ephemeral($"Role {role.Mention} is already a bypass role."));

            cfg.BypassRoleIds.Add(role.Id);
            _data.SaveGuildConfig(Context.GuildId, cfg);

            _ = _logging.LogAsync(Bot, "verification.config.updated",
                LoggingService.BuildEmbed("Bypass Role Added",
                    $"{role.Mention} now bypasses the verification system.", Color.Teal)
                    .AddField("Updated By", Context.Author.Mention, true));

            return Response(CommandHelper.Ephemeral($"Added {role.Mention} to verification bypass list."));
        }

        // ── /config verification remove-bypass-role ──────────────────────

        [SlashCommand("remove-bypass-role")]
        [Description("Remove a role from the verification bypass list.")]
        public IResult RemoveBypassRole(
            [Description("The Discord role to remove from the bypass list.")] IRole role)
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);
            if (!cfg.BypassRoleIds.Remove(role.Id))
                return Response(CommandHelper.Ephemeral($"Role {role.Mention} is not currently a bypass role."));

            _data.SaveGuildConfig(Context.GuildId, cfg);

            _ = _logging.LogAsync(Bot, "verification.config.updated",
                LoggingService.BuildEmbed("Bypass Role Removed",
                    $"{role.Mention} no longer bypasses the verification system.", Color.Orange)
                    .AddField("Updated By", Context.Author.Mention, true));

            return Response(CommandHelper.Ephemeral($"Removed {role.Mention} from verification bypass list."));
        }

        // ── /config verification enable ───────────────────────────────────

        [SlashCommand("enable")]
        [Description("Enable the verification system for this server.")]
        public async Task<IResult> Enable()
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);

            if (cfg.Enabled)
                return Response(CommandHelper.Ephemeral("Verification is already **enabled**."));

            if (cfg.VerificationChannelId == 0)
                return Response(CommandHelper.Ephemeral(
                    "No verification channel configured. Run `/config verification set-channel` first."));

            cfg.Enabled = true;
            _data.SaveGuildConfig(Context.GuildId, cfg);

            // Ensure the embed is live in the channel
            await _verification.RefreshVerificationEmbedAsync(Context.GuildId);

            _ = _logging.LogAsync(Bot, "verification.config.enabled",
                LoggingService.BuildEmbed("Verification Enabled ✅",
                    "The verification system is now **active**.", Color.Green)
                    .AddField("Enabled By", Context.Author.Mention, true)
                    .AddField("Channel",    $"<#{cfg.VerificationChannelId}>", true)
                    .AddField("Timeout",    $"{cfg.TimeoutSeconds + cfg.GracePeriodSeconds}s", true)
                    .AddField("Action",     cfg.FailureAction.ToString(), true));

            // If the failure action is LogOnly and no log channel is set, warn immediately
            var logOnlyWarning = cfg.FailureAction == FailureAction.LogOnly && !HasLogChannelConfigured()
                ? "\n\n> ⚠️ **Action is `LogOnly` but no log channel is configured.** Timeouts will only appear in the console.\n" +
                  "> Run `/admin logs set verification.member.timeout #channel` (or use `all`) to route them somewhere visible."
                : string.Empty;

            return Response(CommandHelper.Ephemeral($"Verification system **enabled**. New members will be timed from join.{logOnlyWarning}"));
        }

        // ── /config verification disable ──────────────────────────────────

        [SlashCommand("disable")]
        [Description("Disable the verification system for this server.")]
        public IResult Disable()
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var cfg = _data.GetOrCreateGuildConfig(Context.GuildId);

            if (!cfg.Enabled)
                return Response(CommandHelper.Ephemeral("Verification is already **disabled**."));

            cfg.Enabled = false;
            _data.SaveGuildConfig(Context.GuildId, cfg);

            _ = _logging.LogAsync(Bot, "verification.config.disabled",
                LoggingService.BuildEmbed("Verification Disabled 🔴",
                    "The verification system has been **disabled**.", Color.Red)
                    .AddField("Disabled By", Context.Author.Mention, true));

            return Response(CommandHelper.Ephemeral("Verification system **disabled**. New members will no longer be timed."));
        }

        // ── /config verification status ───────────────────────────────────

        [SlashCommand("status")]
        [Description("Show the current verification configuration for this server.")]
        public IResult Status()
        {
            var result = _data.CheckPermission(Context.Author, Context.Command!.ToString()!);
            if (!result.IsAllowed)
                return Response(CommandHelper.PermissionDenied(
                    Context.Command!.ToString()!, result.RequiredLevel!, result.GrantingRoles));

            var cfg = _data.GetGuildConfig(Context.GuildId);
            if (cfg == null)
                return Response(CommandHelper.Ephemeral("No configuration exists for this server yet."));

            var embedColor = cfg.Enabled ? Color.Green : Color.Red;

            var embed = new LocalEmbed()
                .WithTitle("Verification System Configuration")
                .WithColor(embedColor)
                .WithTimestamp(DateTimeOffset.UtcNow)
                .WithFooter("Zodiac's Helper • Verification System")
                .AddField("Status",          cfg.Enabled ? "✅ Enabled" : "🔴 Disabled",          true)
                .AddField("Timeout",         $"{cfg.TimeoutSeconds}s",                            true)
                .AddField("Grace Period",    $"{cfg.GracePeriodSeconds}s",                        true)
                .AddField("Failure Action",  cfg.FailureAction.ToString(),                        true)
                .AddField("Verify Channel",  cfg.VerificationChannelId != 0
                                                ? $"<#{cfg.VerificationChannelId}>"
                                                : "*(not set)*",                                  true)
                .AddField("Verified Role",   cfg.VerifiedRoleId != 0
                                                ? $"<@&{cfg.VerifiedRoleId}>"
                                                : "*(not set)*",                                  true)
                .AddField("Failure Role",    cfg.FailureRoleId  != 0
                                                ? $"<@&{cfg.FailureRoleId}>"
                                                : "*(not set)*",                                  true);

            return Response(CommandHelper.EphemeralEmbed(embed));
        }

        /// <summary>
        /// Returns true if at least one verification-related (or catch-all) log channel is configured.
        /// Used to warn admins when LogOnly mode has nowhere to send events.
        /// </summary>
        private bool HasLogChannelConfigured()
        {
            var channels = _data.GetLogChannels();
            return channels.ContainsKey("all")
                || channels.ContainsKey("verification.member.timeout")
                || channels.ContainsKey("verification.member.kicked")
                || channels.ContainsKey("verification.member.role-assigned");
        }
    }
}
