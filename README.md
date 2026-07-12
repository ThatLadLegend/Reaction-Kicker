# Reaction Kicker

Discord bot that makes new members click a verify button within a time limit, or face a configured consequence (kick, role, or log).

## How it works

When a member joins, the bot starts a countdown. If they click **Verify** in the configured channel before time runs out they pass; if not, the failure action fires. On restart, remaining time is recalculated from each member's join timestamp so pending timers resume correctly.

## Commands

### `/admin` — Bot administration (Admin by default)

| Command | Description |
|---|---|
| `/admin levels add <name>` | Add a permission level |
| `/admin levels remove <name>` | Remove a permission level |
| `/admin levels list` | List levels and their assigned roles |
| `/admin perms set <command> <level>` | Set the minimum level required for a command |
| `/admin perms add-role <level> <role>` | Add a Discord role to a permission level |
| `/admin perms remove-role <level> <role>` | Remove a Discord role from a permission level |
| `/admin logs set <event> <channel>` | Route a log event type to a channel |
| `/admin logs clear <event>` | Clear the log channel for an event type |
| `/admin logs list` | List all configured log channels |

### `/config verification` — Verification setup (Admin by default)

| Command | Description |
|---|---|
| `/config verification set-channel <channel>` | Channel to post the verify button embed in |
| `/config verification set-timeout <seconds>` | Time members have to verify (30s – 86400s) |
| `/config verification set-grace <seconds>` | Extra time after timeout before the failure action fires |
| `/config verification set-action <action>` | Failure action: `Kick`, `AssignRole`, or `LogOnly` |
| `/config verification set-role verified <role>` | Role granted on successful verification |
| `/config verification set-role failure <role>` | Role assigned when `AssignRole` fires |
| `/config verification add-bypass-role <role>` | Add a role that skips verification |
| `/config verification remove-bypass-role <role>` | Remove a bypass role |
| `/config verification enable` | Enable verification for this server |
| `/config verification disable` | Disable verification for this server |
| `/config verification status` | Show current config |

### `/verification` — Operational (Moderator by default)

| Command | Description |
|---|---|
| `/verification stats` | Verified / bypassed / unverified member counts |
| `/verification simulate-join [member] [timeout]` | Start a real verification timer for any member (testing) |
| `/verification cancel-timer [member]` | Cancel a running timer without applying the failure action |

## Permission system

Levels run lowest → highest (default: `Moderator` → `Admin`). Each command maps to a minimum level. Discord Administrators always pass regardless.

## Failure actions

| Action | Behaviour |
|---|---|
| `Kick` | Kicks the member |
| `AssignRole` | Assigns the configured failure role |
| `LogOnly` | Logs the timeout, no Discord action taken |

## Bypass conditions

Members skip verification if they have the Discord **Administrator** permission, hold a role mapped to any permission level, or hold a role on the bypass list.

## Log events

Configured via `/admin logs set`. Use `all` to catch everything in one channel.

| Category | Events |
|---|---|
| Verification lifecycle | `verification.member.joined`, `.verified`, `.timeout`, `.kicked`, `.role-assigned`, `.bypassed`, `.cancelled` |
| Config changes | `verification.config.updated`, `.enabled`, `.disabled` |
| Admin | `admin.levels.updated`, `admin.perms.updated`, `admin.logs.updated`, `admin.perms.failed` |
| Commands | `command.executed`, `command.autocomplete`, `error` |
| Catch-all | `all` |

## Setup

1. Clone the repo and open in Visual Studio or `dotnet run`.
2. On first launch a `config.json` is generated — fill in your bot `Token` and `ClientId`.
3. Invite the bot using the link printed to the console on startup.
4. Use `/config verification` to configure the system and `/config verification enable` to activate it.
