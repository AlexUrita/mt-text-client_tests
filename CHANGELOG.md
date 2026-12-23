# Changelog

All user-visible changes to MTTextClient are recorded here.

The format is loosely based on [Keep a Changelog](https://keepachangelog.com/).
Versions follow [SemVer](https://semver.org).

---

## Unreleased

### Alerts: trigger key

- `mt_alerts_save` has a new `trigger_key`, so an alert can start a saved trigger with an `ALERT_TRIGGER` condition. The client always sent an empty trigger before.
- Changing an alert without `trigger_key` keeps its current key; before, it was erased. If the alert is not in the alert list, nothing is sent (`alert_not_found`).
- `mt_alerts_list` shows `triggerKey`.

### Orders: partial close and cancel for one pair

Live 2026-12-23 (binance / bybit / okx servers):
- `mt_orders_close` with `percentage` below 100 closed the whole position and reported "CLOSED 50%": the core ignores the percentage. It now sends a reduce-only market order for that share, rounded down to the pair's size step, and reports the size left. A share below the smallest order size is refused (`close_size_too_small`).
- The core keeps the TP/SL at the old size after a partial close (binance also drops the TP order). The reply carries a warning and `TpslQuantity`.
- Closing exactly 50% of a position with one TP/SL splits the TP/SL and closes one part, so the half that stays keeps a TP/SL of the right size (`Method: TPSL_SPLIT`). Any other share, or a split that is not possible, uses the reduce-only order and the warning.
- `mt_orders_cancel_all` with `symbol` cancelled nothing: the core matches lower-case pairs only, and binance / okx still answered OK. The pair is now sent in lower case, and the orders are read back before success is reported.
- `mt_orders_close_by_tpsl` with several TP/SLs on the same side no longer advises passing a side; it names the ways that work (`multiple_tpsl`).
- `mt_orders_split` without `percentage` used 50, which put the second part's stop loss about 60% below the price. The default is now 0.01, about one tick.
- `mt_tpsl_panic` on one of several TP/SLs reported a failure after closing its part, because the rest of the position was still open. It now compares the size before and after, and ignores a position on the other side.
- `mt_tpsl_panic` / `panic_many`: a close the core accepted but has not finished is reported as probably still closing (`StillClosing` counts them) instead of "No row closed".

### Notifications: the text, not only the name

`mt_notifications_list` showed each notification as its name twice (`AutoStop | AutoStop`). It now adds the core's text, written by the vendor converter: for an auto-stop the reason, the limit, the balance and how many algorithms were stopped or paused and until when. That is the only sign of a pause, because a paused algorithm still reads as running. The name stays in front of the text. `data.Items` lists time, type and full message, newest first.

### Auto-stops: every option, and auto-stops on reports

The client could create only a max-loss auto-stop on balance with the Stop action. Live 2026-12-22 (binance / bybit / okx servers), both kinds:
- `mt_autostops_add` / `edit` set the target profit, the pause action (length, keywords), panic sell with a symbol whitelist, and `stop=false` for pause-only or panic-only. `max_loss` is no longer required when another condition is given; `off` removes a condition on edit.
- `kind=reports` creates and manages auto-stops on reports: period, markets, symbols, opened-by, emulated trades, liquidation loss and count. `start` / `stop` / `delete` take `kind` too; without it they act on balance auto-stops, as before.
- `mt_autostops_list` shows all settings of both kinds.
- Nothing is dropped silently any more: a name or keyword with a space and an unknown market used to disappear and the write went on without them. A bad value, an incomplete auto-stop or a threshold of 0 (it would trigger at once) is `invalid_request` and nothing is sent.
- `panic_sell=false`, `exclude_keywords=false` and an empty `keywords` now take effect on edit.
- An index is resolved only on a fresh full list. When the core sends none, the call is `unconfirmed` instead of using the previous list or showing 0 auto-stops.

### Triggers: real records, and start / stop / delete by id

`mt_triggers_list` showed only the class name of each push (`MTShared.Network.TriggerRequestData`), so no trigger id was visible and nothing could be started, stopped or deleted. The core sends its complete lists on the subscription (live 2026-12-22, binance / bybit / okx servers):
- `mt_triggers_list` fetches a fresh list and returns id, name, running state, conditions and actions in `data.Triggers`. No list in time is `unconfirmed`, never "0 triggers".
- `mt_triggers_start` / `stop` / `delete` take ids (`123` or `123,456`) and send the full records as a list, as the native client does. `mt_triggers_save` takes one trigger or a list, accepts type names (`ORDER_PLACED_TRIGGER`) and refuses a missing type, name, condition or action before anything is sent.
- Every write is judged by the core's success flag and a fresh list; `data.Ids` holds the ids.
- `mt_triggers_start_all` / `stop_all` act on the whole account and now require `confirm=true`.
- Unsubscribe works: the subscription used request id 0, for which it was never sent, and a later subscribe then delivered nothing.
- `count` is honoured (the `--count N` form was ignored).

### Numbers sent to the core no longer follow the machine's culture

Under a decimal-comma culture (ru-RU, de-DE, …) values reached the core reshaped (PR #69 review point 5): bulk_edit `set`, create overrides and `profile_settings update` sent `JValue.ToString()` ("1,4", read as 14); `--max-loss 8,5` parsed as 85 (`NumberStyles.Any` reads the comma as a thousands separator); `SanitizeNumeric` dropped the comma so tp / sl "1,5" became 15; `core restart --wait` was culture-formatted. The process now runs under the invariant culture (`Program.UseInvariantCulture`, first thing in `Main`), those write sites format with `InvariantNumbers.Text`, `--max-loss` parses with `NumberStyles.Float` (a comma is refused), and `tp_percent` / `sl_percent` / `trailing_spread` text must be a plain '.' decimal or the call is refused.
### `import`: no algorithms in a folder that is not on the core

The import looked for each new folder's server-assigned id once after a fixed 300 ms; the core announces it in its next list push (~650 ms on a remote core), so the lookup could miss and the folder's algorithms were saved with the client-side folder id, a folder that does not exist, while the import still said "complete" (PR #69 review point 3). The lookup now polls for up to 3 s (`ImportGroupRemap.AwaitGroupId`); the algorithms of a folder that is still not found, or that the core rejected, are held back, and the import reports PARTIAL with `GroupsUnmapped` / `AlgosHeldBack`.
### `algos stop-all`: "accepted" only when the request was sent

STOP_ALL replied "accepted (async)" for every missing ack, including when nothing left the client: no connection, the circuit breaker open after repeated timeouts, or the rate limiter refusing (PR #69 review point 2). An emergency stop-all could therefore report success without reaching the core. The awaited-request gate (`CoreConnection.AdmitRequest`) now reports a `RequestSendState`, and START_ALL / STOP_ALL without a reply return `Fail(..., "not_sent")` with the reason when nothing was sent; a sent STOP_ALL without an ack is still "accepted (async)", a sent START_ALL still `unconfirmed`.

### AutoBuy: real records, and start / stop / delete by id

`mt_autobuy_list` showed only the class name of each event (`AutoBuyResultSubscribedData`), so no AutoBuy id was visible and nothing could be started, stopped or deleted. The core sends the complete list on subscribe (live 2026-12-22, binance / bybit / okx servers):
- `mt_autobuy_list` fetches a fresh list and returns every record with its id in `data.AutoBuys`, plus the number of asset pairs per market. No list in time is `unconfirmed`, never "0 AutoBuys".
- `mt_autobuy_start` / `stop` / `delete` take ids (`123` or `123,456`; `{"autoBuyIds":[...]}` still works). `applyToAll` is refused: it would act on every AutoBuy on the account.
- `mt_autobuy_save` takes one AutoBuy, a list or `{"autoBuys":[...]}`, and refuses a missing name, market, asset or amount, or an interval under 15 s, before anything is sent. `minimumBalance` is the minimum balance of the asset being BOUGHT.
- Writes are judged by the core's success flag and a fresh list; `data.Ids` holds the ids.
- Unsubscribe works: the subscription used request id 0, for which it was never sent, and a later subscribe then delivered nothing.
- `count` is honoured (the `--count N` form was ignored).

### Vendor re-pin: MTShared 0.7.26899 → 0.7.26951

`MTShared.dll` is re-pinned to MTCore **0.7.26951** on all five RIDs. The source is the `BotClient/lib/MTShared.dll` of the 726951 linux-arm64 archive (no Windows installer for this build yet); the x64 RIDs are the same IL with the PE Machine set to x64 by `scripts/patch_mtshared_arm64.py` (the recipe reproduces the 26899 win-x64 hash from the 26899 arm64 DLL exactly). No wire change: the reflector diff is one new default interface method, `IExchangeUtils.ResolveBalanceMarketType` (Bybit / OKX return SPOT), and the decompiled-source diff adds only that, a `(deleted)` suffix trim in `MTSharedUtils` and the build constants. LiteNetLib unchanged. `ExpectedCoreBuild` and the pin tests move to 0.7.26951.

### Connections: a silent core's reconnect no longer moves the active connection

Raised in review of upstream PR #69; reproduced 2026-12-21 with the 3 servers connected
(active = bybit-server, its traffic stale for 40 s): after the liveness watchdog's forced
reconnect the active connection was okx-server (3/3), so a later write without an
explicit profile would reach another account; and each silence produced 2-3 forced
reconnects because every pump worker scans every connection.
- The watchdog now reconnects in place (removes and disposes the stale connection, then
  connects) instead of going through the public `Disconnect`, which unregistered
  auto-reconnect and handed the active name to another profile.
- The 60 s per-profile guard is claimed atomically (`TryClaimForcedReconnect`): one
  silence, one reconnect.
- A dropped connection of a persistent (auto-reconnecting) profile keeps the active name;
  until it reconnects, commands on it fail as not connected rather than going to another
  core. An explicit `disconnect` still moves the active name as before.
### Auto-stops: a bad index is refused, and writes are confirmed by read-back

Raised in review of upstream PR #69; confirmed live 2026-12-21 on the 3 servers:
- `mt_autostops_edit` / `delete` turned a non-numeric `index` into `0` (the call acted
  on auto-stop #0), and `mt_autostops_start` / `stop` dropped it (the call acted on every
  auto-stop). An index, when given, must now be a non-negative integer; an omitted one
  still means "all" for start / stop. The REPL `autostops start|stop <token>` refuses a
  non-index token too.
- add / edit / delete / start / stop reported success after a refresh without comparing.
  Each now waits (≤ 3 s) for a fresh auto-stop list that shows the change — the new
  entry, the new settings, the id gone, the running state — and otherwise returns
  `unconfirmed`. Edit changes a copy, so the stored entry is never mistaken for the
  core's answer. The native client also confirms these only through the core's pushed
  list events.

### `reports export` / `fleet-export`: default file names no longer collide

Live 2026-12-21: the default file was `~/mt-reports/reports_<UTC yyyyMMdd_HHmmss>.csv`,
so binance-server and bybit-server exporting in the same second got one name and the
second export silently replaced the first (binance-server's 14 trades lost under
bybit-server's 121). The default is now `reports_<profile>_<UTC yyyyMMdd_HHmmss_fff>.csv`
(`reports_fleet_…` for the merged export), and an existing file gets a `-2`, `-3`, …
suffix instead of being overwritten. An explicit `path` is still written as given.

### `algos start-verify` and `orders split` / `join` stop waiting out fixed sleeps

- `algos start-verify` slept its whole `wait_secs` window (the suite passes 6 s) before
  a single read. It now polls the algo store every 100 ms and returns as soon as the
  algo is verified; a silent init failure never verifies, so it still waits the full
  window. `waitedSecs` is now the actual wait, to 0.1 s.
- `orders split` / `join` slept 750 ms before the first TPSL-book read-back. The book is
  now read first and the pause only sits between reads.

### `exchange screen`: `max_lot_notional` skips pairs whose smallest lot is too expensive

Live 2026-12-21 (okx-server): a Depth Shots group with an emulated 1 USDT order placed
nothing on INIT-USDT-SWAP — the core rounds the order DOWN to the step (10 contracts at
0.228 = 2.28 USDT), so it became 0 — while WLD-USDT-SWAP (step 1) placed every time. The
suite's screen pick follows the 24h volume ranking, so the test failed whenever such a
pair ranked into its slot. `max_lot_notional=N` drops pairs whose max(MinQty, StepSize) ×
mark price exceeds N; the criteria echo it as `MaxLotNotional`.

### `orders close-by-tpsl`: the "still settling" reply names the position

Live 2026-12-21 (bybit-server): the core acks a panic on receipt and closes the
position 0.3–44 s later, so about 1 in 8 calls ended on "ack OK; position still
shows open". That reply now names the symbol and side, says the core can take up
to ~45 s, and returns `data` (`Symbol`, `Side`, `TpslId`, `Outcome = "settling"`)
so callers can wait on the position book instead of parsing text.

### Order and account refreshes stop waiting once every market replied

Transient UDS reads (`ForceRefreshOrders` / `ForceRefreshAccount`) always slept the
full post-first-drop grace (~720–1,000 ms on the servers). Measured live
(2026-12-21): account info sends one drop per market within ~60 ms (binance SPOT +
FUTURES + DELIVERY, bybit / okx SPOT + FUTURES); open orders arrive in one small
drop per market; later 100-order pages hold only closed-order history. The read now
ends as soon as every expected market replied and, for orders, the latest page is
not full (`Core/SnapshotCompletion.cs`). A missing market keeps the old full wait.
Reads went from ~720–1,000 ms to ~280–470 ms.

### `algos start` / `stop` and `orders cancel` verify the outcome

The core acknowledges these on receipt, not on outcome (live, 2026-12-18):

- **`algos start`** reported "START ✓" for a Depth Shots group whose filters match
  no pair; the core raised `TradeListEmpty`, never created it, and a later stop
  answered "Unknown algorithm ID". START now reads the running state back (≤ 3 s)
  and fails with `not_running` (naming `TradeListEmpty` when it arrived).
- **`algos stop`** returned while the store still showed the algo running for up
  to ~1.5 s, so an immediate `algos config-set` was refused; STOP now waits for
  the stopped state (≤ 3 s).
- **`orders cancel`**: the bybit core answers OK to a cancel of an already
  cancelled order (binance / okx answer "[CANCELED] status"), so a stale id —
  e.g. the old id after a move replaced the order — printed "CANCELLED ✓" while
  the live replacement stayed open. When a fresh book read did not contain the
  id, the result is now `not_active` ("nothing to cancel").

### Batch algo tools: confirm, explicit targets, no target injection

`mt_algos_batch_start` / `_stop` / `_config` (coverage v26 security review):

- **confirm is required** (registry-gated). Since algo search also matches the
  label, a broad pattern could start / stop / reconfigure many algos with no
  confirmation, while `start_all` / `stop_all` already needed it.
- **A target is required**: `profiles`, the single `profile` (now honoured — it
  used to be ignored), or `all_servers=true`. `batch_stop` / `batch_config`
  without profiles silently ran on every connected server.
- **No whitespace in `algo` / `key` / `value`** (a JSON object / array value may
  contain spaces). The command reads every token after them as a profile name,
  so `algo="Shot okx-server"` silently added okx-server as a target.

Confirmation tiers are now 59 registry-gated / 19 command-level / 201 without a
confirm property (190 command surface + 13 read-only diagnostics).

### `core dashboard`: plain `Server` name; event-dispatch errors no longer swallowed

- `core dashboard` marked the active connection by appending `" *"` to `Server`, which leaked into the JSON (`"okx-server *"`) and broke `data[Server=<name>]` lookups. `Server` is now the plain name, with a new boolean `Active` column.
- `CoreConnection.PollEvents` wrapped the SDK's event dispatch in `catch { }`, so any exception thrown by a subscription callback (or the SDK) vanished. The pump still survives it, but each error is now counted (`DispatchErrors` in `status`, list and single view) and reported on stderr as `[PUMP] [<profile>] event dispatch error …` with the throwing frame (first occurrence of each distinct error, then every 100th; `DispatchErrorLog`).

### Market-data subscriptions: lowercase wire symbol, allocated ids, held callbacks

`mt_marketdata_*_subscribe` replied "Subscribed" but no stream ever updated (live 2026-12-16, core 0.7.26893): `mt_subscriptions_status` showed every `market:*` key `NotSubscribed` with id 0, trades and mark price stayed empty, and depth/klines only held their initial snapshot. Three client causes, all in `CoreConnection`:

- **Symbol casing:** the symbol went on the wire uppercase; the CORE keys symbols lowercase (the panic-sell precedent). Same build, same 8 s: `BTCUSDT` streamed 0 trades, `btcusdt` streamed 100. `WireSymbol()` now lowercases for subscribe and unsubscribe; cache keys keep the caller's symbol.
- **Request id 0:** new subscriptions passed requestID `0` instead of `-1` (the SDK's "allocate" default), so every subscription of a kind shared id 0 (callbacks overwrote each other, status showed `NotSubscribed`, and `Unsubscribe*` never sent because it skips id 0). `SubscribeRequestId()` passes `-1` for a new subscription.
- **Callback lifetime:** the SDK holds callbacks as `WeakDelegate` and skips dead ones; these lambdas capture locals, so nothing kept them alive past a GC. They are now held in `_marketDataCallbacks` until unsubscribe. Ticker gets the same id/lifetime fix.

Mark price is tracked separately: it still delivered nothing in the live experiment with all three fixes applied.
### Vendor re-pin: MTShared 0.7.26893 → 0.7.26899

`MTShared.dll` is re-pinned to MTCore **0.7.26899** (regression sprint 33, the first **public** build since 0.7.26262: `BuildInfo.IsPublic = true`) on all five RIDs; arm64 RIDs PE-patched with `scripts/patch_mtshared_arm64.py`. Version-only rebuild: the reflector diff is empty (0 added / removed / changed types), and a decompiled-source diff shows only the build constants, version strings and the public flag. LiteNetLib unchanged. `ExpectedCoreBuild` and the pin tests move to 0.7.26899.
### `monitor`: the `@profile` argument is honored

Every `mt_monitor_*` call answered for the ACTIVE connection: the MCP layer sends `monitor <sub> @<profile>`, but `MonitorCommand` never read the token (live 2026-12-16: with okx-server active, `mt_monitor_status profile=binance-server` answered `[okx-server]`, and an unknown profile was not rejected). The token is now stripped and resolved like the other routed commands: an unknown profile fails with `No connection '<name>'`, a disconnected one with `[<name>] Not connected.`, and no profile still means the active connection. `start`/`stop` therefore act on the requested core.

### `tpsl cancel_many`: shorter poll while waiting for ids to leave the book

The wait slept 750 ms between TPSL book reads that already take about 1.3 s each on a remote core. The gap is now 200 ms (`TPSL_GONE_POLL_MS`), saving about 0.5 s per retry; the 6 s window and the two-read absence confirmation are unchanged.
### `tpsl join`: an ERROR reply with text is never reported as applied

The book-evidence path (added because a routed join replies ERROR + empty message on bybit/okx while the merge applies) accepted ANY non-OK reply. An ERROR carrying a real message, plus an unrelated book change that happened to match, could be reported as "applied". Book attribution now runs only for an OK reply or an ERROR with an empty message (`TpslJoinEvidence.ReplyAllowsBookAttribution`); otherwise the join is reported `unconfirmed`. When the reply was ERROR + empty, the result now carries `Warning` and `VerifiedBy = "tpsl_book"`, and the message says so.

### Vendor re-pin: MTShared 0.7.26869 → 0.7.26893

`MTShared.dll` is re-pinned to MTCore **0.7.26893** (regression sprint 33) on all
5 RIDs, with `ExpectedCoreBuild` in lockstep. It is a version-only rebuild: the
public API diff is empty (941 → 941 types), and a deep diff (all fields with
constant/enum values, attributes and every method's IL) differs only in the four
`MTShared.BuildInfo` version constants. No call-site migration. `LiteNetLib.dll`
is unchanged.

### `tpsl cancel-many` no longer reports the last id unconfirmed while it is leaving the book

`tpsl cancel-many` checked the TPSL book with one read immediately after the
last cancel's ack, so the id cancelled last (the one with the least time to
leave) could still be listed: live on binance-server, 3 cancels reported
`2 confirmed, 1 not confirmed` with an OK ack on the third, and the next
`tpsl list` a second later was empty. It now polls the book like the single
`tpsl cancel` does (every 750 ms, up to 6 s) until every dispatched id is gone,
confirmed by two consecutive settled reads. An OK ack alone still never counts
as a cancellation, and a dispatched id still listed when the window ends stays
`unconfirmed`.

### `tpsl join` now reaches the core and reports the real outcome

`mt_tpsl_join` sent its `TPSLInfoListData` with the list-level
`requestExchangeType` unset (only the entries carried it), so MTCore dropped
the request silently: no ack, TPSL book unchanged, while `orders_join` on the
same parts applied. The list is now stamped with the profile's exchange
(`CoreConnection.PrepareJoinRequest`). The core's reply still cannot prove a
join (live on 0.7.26869: binance replies OK with an empty message, bybit and
okx reply ERROR with an empty message, and the merge applied on all three), so
the outcome is attributed from the TPSL book (`TpslJoinEvidence`): every
requested part gone and exactly one new entry on the same symbol and side with
their total qty. The result now carries `NewId`, `Qty`, `TpslAfter` and the
raw core reply.

### MTCore 0.7.26869 vendor upgrade

Re-pinned every RID's `MTShared.dll` to 0.7.26869 (x64 RIDs: the win-x64 build
bytes, matching the `MoonTrader-windows-x86_64-version_726869.exe` installer;
arm64 RIDs: the same assembly, PE Machine normalized). The wire format is
unchanged from 0.7.26832: the public API, every type's fields, enum values and
method IL are identical, and only the `MTShared.BuildInfo` version constants
differ. No call-site changes; `ExpectedCoreBuild` is now `0.7.26869`.
`LiteNetLib.dll` is unchanged. The macOS/Linux archive URLs still reference
725925 (726869 is not published).

## 0.11.0 — release candidate (2026-12-01)

### Algorithm type coverage and honest write outcomes

The public type-coverage change (PR #64) is included in this candidate, merged
with the release work rather than shipped as a separate patch.

* Algorithm types: the catalog covers Vector (`VA`, `VG`), Averages (`AV`,
  `AG`), Shot Detect (`BA`, `BG`) and Depth Shots (`DG`), with the legacy `DSG`
  scanner alias. A group type that has both a single and a group signature
  requires an explicit `signature`; a signature belonging to another type is
  rejected with `signature_invalid` before any scan or write. The core-internal
  type name is resolved from the signature, so a display label can no longer be
  stored where the core expects its class name.
* Display names: `name` is the core type name; the operator's label lives in
  `description` and the existing `info` argument. `list`, duplicate detection
  and `rename` read the same label, and `mt-algo-*` / flag-shaped labels are
  reserved (case-insensitively). `algos create` keeps spaces and quotes in a
  new name and rejects unknown or value-less flags.
* MCP argument contract: unknown arguments to `mt_algos_create` are rejected
  and accepted argument values are validated at the gateway. Bundled and core
  template lookups fail closed: a template whose signature or core name does
  not match is never used and never silently replaced.
* Write outcomes: `algos create`, `save`, `save+start`, `rename`, `delete`,
  `toggle-debug`, `start` and `stop` report `unconfirmed` when the core sends
  no notification. A null notification can mean the reply timed out or a guard
  (circuit breaker, rate limit, missing transport) refused the send; both are
  reported as unconfirmed with a read-back instruction, never as success.
* Vendor reply text: a reply counts as applied only when it matches a known
  positive shape (`success`, `done`, `Split done: N ok, 0 failed`,
  `success: no errors`, structured `{"success":true}`, …). Any other text,
  including `Joined N orders` or `Moved 2 orders`, is `unconfirmed` so the
  caller reads the state back; failure and no-work wording is still classified
  as rejected/no-change.
* Account margin: `account margin [asset]` and the `Margin` block on
  `account summary` report total, used/occupied and available for an asset.
  Used comes from the sum of open position margins when the core reports them;
  a unified account whose balance row is labelled `SPOT` no longer forces its
  locked amount to be presented as the futures split. When no position margin
  is available the raw locked amount is returned with `split_available: false`
  (issue #43).
* Static test isolation: the MCP fixture now starts the client with an empty
  temporary home directory unless `MTC_TESTING_ENV=1`, so a local
  `dotnet test --filter "Category=Static|Category=Unit"` cannot reach profiles
  in the developer's home. The all-tools dispatch sweep is skipped in the
  testing environment (issue #62).
* Algorithm operation rules for the fleet: emulated-row readback, runtime-only
  group children and the Trade-Latency stop rule are documented in
  `docs/algorithm-operations.md`; no code path claims to enumerate or stop
  group children it does not own.

### Public 0.7.26262 support

This candidate merges the public PRs (#58 reports hardening, #60 market-isolated
trade pairs, #61 optional diagnostics and resumable history), the public
type-coverage change (#64), the connect readiness wait, and the 0.10.0 integrity
pass onto one tree, and re-pins the vendor assemblies to the public MTCore
0.7.26262 release on all five platforms.

* Vendor pin: `lib/vendor.json` moves to version `726262` / core build
  `0.7.26262`. The archive SHA-256 values are the vendor-published values, every
  archive URL was checked against the published release, and the extracted pairs
  are verified against their per-file entries on every build. No `version.txt` is
  tracked in this tree. The client reports a build mismatch against any other
  core build.
* Wire layout: the 0.7.26262 assemblies append `openTradesLimitSettings` to
  `OrderRequestData` and `orderLifetime` to `SignalData`. `VendorWireLayoutUnitTests`
  round-trips both through the pinned serializer; the limit block is written on
  every order request, not only when the limit is on. The client sends the default
  struct (`isOn=false`, `scope=WITHIN_ALGORITHM`, `maxOpenTrades=0`), which is not
  the vendor's `OFF` constant (`maxOpenTrades=1`); the assertion drives the client's
  own builder so it tests the bytes actually sent. Live-core acceptance of the order
  layout is proven against a running 0.7.26262 core: a LIMIT order was placed,
  acknowledged `NEW`, and cancelled to `CANCELED`; a below-minimum order was rejected
  and surfaced as `success:false`. The order was **emulated** — no venue dispatch, no
  funds moved — so this proves the wire and the core parser, not venue acceptance.
  Signal sends and `ORDER_SIZE` argument edits against the new layout remain
  untested (see "Not covered").
* Tool surface: 278 tools advertised (265 command surface + 13 read-only
  diagnostics). Confirmation partitions 54 registry-gated / 19 command-level /
  205 without a confirm property.
* Connect readiness: `connect` waits for the link and the first core status
  before returning; `--no-wait` opts out.
* Reports: a request that receives no reply is a failed read, not an empty
  success; row sets are filtered through one readability path; a detected
  build mismatch is surfaced on the result.
* Diagnostics: optional read-only companion tools with bounded history,
  cursors and evidence export; no remediation ownership.
* Diagnostics companion startup: the listener retries a bind failure in place
  (3 attempts, 40 ms apart) and the launcher retries once on fresh ports, both
  gated on the bind-failure marker. A non-bind startup failure is reported with
  its exception type and message and is not retried. Behaviour change: the
  companion now prints the exception type and message to stderr on a non-bind
  startup failure where it previously printed one fixed sentence; that text goes
  to the operator's own log on the host running the companion.
* Merge resolutions worth naming: the registry-surface conflicts
  (`Core/ToolRegistry.cs`, `Commands/ICommand.cs`, `Commands/CommandRegistry.cs`)
  were resolved by hand — the registry keeps both the enum property support and
  the confirm-gate surface, `CommandResult.Fail` keeps the stable error-code
  parameter, and the command registry keeps the observer notification on the
  exception path.
* Public hygiene: CLI help and examples carry generic placeholders, never an
  operator profile name; a static scan rejects profile-shaped identifiers in
  the shipped tree. The live MCP smoke validates each tool's payload (not just
  the JSON-RPC envelope) and has a `--self-test` negative control where an
  empty result object must fail.

### Not covered

* Signal sends (`orderLifetime`) and `ORDER_SIZE` argument edits against the
  0.7.26262 layout: no live core has received either from this client.
* Venue dispatch for any order: the live probe order was emulated.
* The earlier osx-arm64 diagnostics-gate failures occurred under concurrent
  load, including default priority. The history test now retries one transient
  per-exchange timeout with unchanged marker/cursor assertions; the 60-second
  fleet deadline does not change the companion's 2-second per-read contract.
  See `docs/mtdiag-companion.md`.

## 0.10.0 — 2026-11-24

### Integrity pass: outcome truth, safety guards, and readiness

A consolidated pass over the order, protection, reporting, readiness and
monitoring paths. On the paths covered here, where the client used to report a
request as successful because a reply arrived, it now reports what the wire
evidence actually proves; a request that cannot be confirmed is reported as
`unconfirmed` or `read_failed` with the reason, not as success. Bulk paths
aggregate their rows: all-timeout is `unconfirmed`, all-rejected is
`bulk_failed`, and a mixed result is `PARTIAL` with applied/timed-out/rejected
counts.

* Order and snapshot arguments are validated before a connection lookup, with
  stable error codes in the body, nested error and MCP envelope. Snapshot
  restore previews report a dry-run total and reject malformed snapshots
  without changing settings.
* TPSL split is withheld unless the connected build has a recorded positive
  case; no build currently qualifies, so the known destructive path is not
  reachable. Split results are checked for correlated, fully protected parts.
* A TPSL reset is confirmed by reading the value back. `tpsl panic` first
  forces a fresh TPSL book, then requires a fresh account read with no matching
  open position before it calls the position closed; a vanished bracket alone is
  `unconfirmed`, and a panic over many rows fails when no row was observed
  closed. `orders cancel-all` and `close-all` return `read_failed` rather than
  an empty success when their work-list read does not arrive.
* Vendor replies are classified by outcome rather than wrapped in success, and
  an ambiguous reply is reported unconfirmed. A single write whose reply never
  arrived (set leverage, panic sell, change margin, import save) is
  `unconfirmed` and tells the caller to read back.
* Reports resolve their date window through one millisecond resolver. Funding
  rows are ledger entries: their amount is included in net P&L once and they
  never enter the trade count, win/loss buckets, win rate or trade averages.
  A reports request that receives no reply is `read_failed`, and a detected
  core/client build mismatch is surfaced on the result.
* Readiness separates transport connection from data state, with a per-profile
  generation clock; a silent link reports stale with completeness unknown, and
  a liveness watchdog reconnects instead of waiting on a dead socket.
  Subscription request state is separate from the last sample. Fleet and
  per-profile auto-stop views share one typed summary and report unknown
  before a store is read.
* Alerts advertise accepted values as enums, decide `ok` and `success` from the
  same evidence with a request-id-bound read-back, and list machine-readable
  rows.
* Algorithm START reports symbol and market prerequisites; scanner groups are
  exempt.
* `docs/tool-contracts.md` records the per-tool confirmation matrix and the
  verified behaviour contracts (278 tools, 54 registry-gated).

### Keep trade pairs and prices separate by market

Trade pairs with the same symbol on different markets now coexist in the
exchange-info cache. Pair lists, search results, and market counts retain every
market, and price updates change only the matching symbol and market, including
updates sent as full pair records.

`mt_exchange_pair_detail` accepts an optional `market_type` (CLI: `exchange detail
<symbol> [market_type]`). Explicit ticker markets and market-specific funding,
fleet, and whitelist lookups use the requested market without borrowing another
market's cached pair. Calls that omit a market prefer FUTURES when available,
then the first available market in numeric order, independent of arrival order.

### Optional native diagnostics and retained history

MTTextClient now provides optional read-only diagnostics through the existing
CLI, REPL and MCP command paths. A separately installed C# companion reads
configured Core logs and Guardian evidence on an explicit diagnostic port,
reusing existing profile authentication and the pinned native transport.
MTCore control and Guardian recovery ownership remain unchanged.

Bounded snapshot, event and explicit fleet collection report source freshness,
partial coverage, attempted profiles and failures. Opt-in investigations can
correlate current evidence with actions and export sanitized bundles. They do
not start automatic monitoring or remediation.

Historical queries traverse configured retained plain and gzip files over an
explicit time window, with bounded pages and no fixed total depth cap. Opaque
query-bound cursors, stable record IDs and private checkpoint files support
replay and interrupted collection. Unknown timestamps, source changes,
unsupported archive integrity and omitted records remain explicit gaps.
Warm queries can reuse bounded in-memory summaries of unchanged files and seek
past out-of-window plain-file blocks; cold queries and overlapping gzip members
still require sequential reads.

Diagnostic CLI output preserves complete JSON and uses failure exit statuses;
MCP and fleet results retain the same error and coverage semantics. Self-contained
companion publishing and an opt-in service example are documented in
`docs/mtdiag-companion.md`. Native OS prerequisites and target-platform acceptance
remain required before installation.

### Reports: silent replies and core/client build skew (public PR #58)

Source-only port of the reports hardening from public PR #58. The integration
branch pins the public 0.7.26262 release and commits the verified vendor
assemblies.

* A `ReportList` request that receives no reply is a failed read, not an empty
  success.
* Unreadable (null) report rows are dropped with a visible note instead of
  crashing the sort and every downstream loop. Query, CSV export, stored sets
  and MCP share the same row filter and report the dropped count.
* A detected core/client build mismatch is surfaced with the reports result so
  a wire-skewed decode is diagnosable.
* The fleet report summary distinguishes a missing reply, an all-unreadable
  reply and an authoritative empty reply instead of printing 0 trades and
  $0.00, and it uses the same row filter.
* Command exceptions keep their type and stack on stderr, and the returned
  message names the exception type.

### MTCore 0.7.26737 vendor upgrade

Re-pinned every RID's `MTShared.dll` to 0.7.26737 (x64 RIDs: the verified
win-x64 installer bytes; arm64 RIDs: the same assembly, PE Machine normalized).
The public API change is additive (sub-account types and `UDPClient` methods), but
`NetworkMessageType` gained `SUBACCOUNTS_*` (153-156) and `BUY_API_LIMITS_RESULT`
(169), shifting every later id by +4/+5 (e.g. `CORE_TO_CLIENT_NOTIFICATION`
157 -> 161, `AUTO_STOP_*` 169-172 -> 174-177). Against a 26737 core the 26721 DLL
missed algo-action acks (30 s timeouts) and returned an empty autostops list.
No call-site changes: the client uses the enum symbolically, so a rebuild against
the new DLL picks up the new ids. Sub-account tools are not exposed yet. The
macOS/Linux archive URLs still reference 725925 (726737 is not published).

### MTCore 0.7.26721 vendor upgrade

Re-pinned the win-x64 `MTShared.dll` to 0.7.26721. That build inserts
`maxOrderBufferType` (byte) + `maxOrderBuffer` (float) into `OrderRequestData`
after `orderAutoAdjustment`, and appends `dontMoveLimitStopAfterPrice` to
`StopLossSettings`; against a 26721 core the old DLL mis-framed every order
request ("sent (response timed out)"). Manual orders leave the new fields at
their defaults, as the native client does.

Auto-stops follow the 26721 schema: `AutoStopOnBalanceData` now carries
`maxLossThreshold` (toggle+value, stored as -|x|), `quoteAsset`, `stopKeywords`,
explicit `stopEnabled`/`pauseEnabled`/`panicSellEnabled` actions; `add` enables
the stop action. The explicit baseline-recalculation request was removed by the
core; `mt_autostops_baseline` now reports the core-pushed baselines
(`AutoStopOnBalanceValuesEvent`), which `mt_autostops_list` also shows. List
output keeps the legacy JSON keys; `algorithmCount`/`currentBalance` are gone.

The osx-arm64, osx-x64, linux-x64 and linux-arm64 pins still carry the older
assemblies: no 726721 archives are published on the CDN yet.

### Callback request completion and timeouts

Callback-based alert, dust, deposit, market-data, profile-settings, and
report-metadata requests now return when a reply arrives instead of waiting
through a fixed delay. A missing reply produces `Timeout` instead of `Waiting...`.
The non-alert methods in this group use a five-second reply timeout; alert
methods retain their configurable timeout, with a two-second default.

These requests now use the connection's shared rate limiter and circuit breaker.
Repeated timeouts can temporarily block subsequent requests on that connection.
`Timeout` can also mean that a guard prevented sending; it does not establish
whether a request was sent or completed. Existing command result envelopes
remain unchanged.

### Panic-sell request targeting and failure reporting

Panic-sell requests now send lowercase symbols and prefer the market of a
matching open position over the trade-pair cache. Without a matching position,
the cached market is used when available, with FUTURES as the fallback.
An explicit core rejection now returns a failed command result with the core's
message. A request that times out remains unconfirmed.

### Pinned MoonTrader 0.7.25589 restore and protocol update

A clean build now downloads the correct public MoonTrader assemblies for the
selected OS and architecture. Application, test, and generator projects all
use the same SHA-256-verified pair; old top-level bundled DLLs are removed.
Verified files work offline, and a verified archive repairs a missing or corrupt
DLL. Windows x64 joins the supported restore targets and PR-gate matrix.
Automatic restore stays on the committed version pin, so a CDN release cannot
silently change the protocol during an ordinary build.

The client targets MTCore 0.7.25589's dedicated algorithm and folder requests
and incremental notifications. Full algorithm snapshots now remove stale live
algorithms and folders while retaining configuration templates. Performance
responses expose the new per-timeframe totals, price deltas, profit factors,
and profit/loss totals in place of the old single summary. CLI and MCP
algorithm operations remain available through the existing command layer.
Single-folder requests now consume the core's actual reply type, and imports
always create folders even when a source ID collides with a destination ID.
Healthy core reports now display the core build alongside system metrics;
build-version mismatches continue to produce a warning.
For C# embedders, algorithm send methods now take `AlgoActionType`, folder
requests use `SendAlgorithmGroupRequest`, and `TradingPerformanceSnapshot.Metrics`
replaces the old count fields and `KeyGroup`. `mt_algos_copy` reports
`RUNNING`/`STOPPED` per algorithm. See `docs/mtcore-25589-protocol.md` for details.

### MCP server: opt-in parallel request dispatch + shared-daemon mode

The MCP server processed requests strictly one-at-a-time, so a single slow
request (e.g. a fleet operation across many profiles) head-of-line-blocked every
other request on the connection — and the only way to parallelize was to spawn
duplicate processes, each rebuilding the full per-profile connection stack
(memory, sockets, and reconnect pressure multiplied by the number of processes).

* **Concurrent, per-profile-gated dispatch — opt-in via `MTC_MCP_PARALLEL=1`.**
  The **default is unchanged**: the strictly-serial loop, responses in request
  order — byte-identical wire behavior for existing integrations. With the flag
  set, each request is dispatched on the thread pool; a per-profile lock
  *serializes* requests to the *same* profile (one operation per connection at a
  time, as before) while *different* profiles run in parallel. Same-profile
  requests are mutually excluded but not ordered — a client that needs strict
  order between two dependent same-profile calls should await each response
  before sending the next (the normal request/response pattern). Fleet /
  profile-less connection tools take an exclusive lock; in-process tools
  (events/metrics) are ungated. Responses are id-correlated and may complete out
  of order — valid JSON-RPC that id-correlating clients (the MCP SDK / mcp-proxy)
  already expect; stdout framing is serialized. Per-profile locks are a fixed
  stripe set, so arbitrary profile names cannot grow state without bound.
* **`--daemon <socket>` mode.** Runs one shared `ConnectionManager` behind a
  Unix domain socket; many clients multiplex over it, so parallel callers no
  longer each spawn a full connection stack. It uses the same per-profile gate
  and, being a new mode, always dispatches concurrently (it does not read
  `MTC_MCP_PARALLEL`, which governs only the stdio path).
* **Concurrency-safety hardening** (behavior-preserving — the serial default's
  wire output is unchanged): the V2 import parser is now per-call and the
  algorithm-clipboard file access is synchronized, closing races newly possible
  only under concurrent dispatch; `_activeConnectionName` failover, the
  connection-array cache, and SSE per-client writes close pre-existing races from
  the always-on multi-worker connection pump / SSE HTTP thread.

Validated on the real binary through a live `mcp-proxy` (StreamableHTTP) with the
MCP SDK client against real cores: 60 concurrent id-correlated calls all routed
back correctly; 4 profiles run in parallel (~0.6 s) while 4 requests to one
profile serialize (~2.1 s); 162 mixed concurrent calls (per-profile + exclusive
fleet + ungated) completed with no loss or deadlock. Static + Unit and real-core
Smoke are green in **both** dispatch modes.

### Daemon mode: production hardening

Hardens `--daemon` for long-lived operation. Behavior of the stdio (`--mcp`) path
is unchanged.

* **Graceful shutdown.** `SIGTERM`/`SIGINT` now cancel the accept loop and drive
  an ordered shutdown — the SSE server is stopped, the listener closed, the
  **socket file unlinked**, and the shared `ConnectionManager` disposed. A
  restart always finds a clean socket path; no manual cleanup between runs.
* **One daemon per socket.** On start the daemon probes the socket: a live daemon
  already listening → it exits `3` instead of clobbering it; a genuinely stale
  socket file → it is unlinked and replaced.
* **Socket permissions.** The unix socket is created `0660` (owner + group
  read/write, no world access) so only the owning user/group can connect.
* **SSE bound to loopback, opt-out.** The optional SSE event server binds
  `127.0.0.1`/`localhost` only (the previous all-interfaces `http://+` wildcard
  attempt is removed) and can be disabled with `MTC_SSE_DISABLE=1`.
* **Bounded in-flight work.** Total concurrently-dispatched requests across all
  clients are bounded by a semaphore (default `256`, set via
  `MTC_DAEMON_MAX_INFLIGHT`); the read loop backpressures rather than spawning
  unbounded concurrent work under a burst. The same bound applies to the parallel
  stdio path.

Covered by `DaemonLifecycleTests` (socket `0660`, live-socket refusal, stale
socket replacement, two concurrent clients, survival of a client disconnect, and
`SIGTERM` unlinking the socket and exiting).

### Algorithm create: clean wire arguments (issue #44)

* **`mt_algos_create` no longer injects a synthetic `_mcp_metadata` block into
  the algorithm's wire arguments.** MTCore 0.7.24554's argument parser rejects
  unknown synthetic keys, so a created/cloned algorithm carrying that block
  could not be started (`StartAlgorithm | Value cannot be null. (Parameter
  'key')`). Clone/copy/paste-based creation now produces startable algorithms on
  0.7.24554 — verified live (clone → `START ✓ / VERIFIED / isRunning=true`). The
  provenance count (passthrough/unknown argument count) is still reported in the
  dry-run preview; it is now computed read-only without mutating `argsJson`.
### Algorithm create / import: use the core's live default templates (issue #44)

The core broadcasts a default-parameter template for every algorithm type (an
`AlgorithmListData` with `isConfigList=true` — the same set the desktop GUI's
"add new algorithm" dialog uses). The client previously discarded this and fell
back to a bundled template file whose argument set could be older or incomplete
than the connected core, so a created/imported algorithm could fail to start
with `StartAlgorithm | Value cannot be null. (Parameter 'obj')`. The client now
keeps these templates and uses them as the source of current-version arguments:

* **`mt_algos_templates`** (new) — list the connected core's default per-type
  templates (signature, type, market, argument count). Read-only.
* **`mt_algos_create`** now clones the core's live template for the requested
  type when no existing algorithm is found on the target, ahead of the bundled
  file. A created algorithm therefore carries the connected core's full
  current-version argument set and is startable. Verified live: creating a
  brand-new `SHOT_DETECT` (a type absent from the bundled file entirely) yields
  the full 86-argument set and `START ✓` with no error.
* **`mt_import_v2`** now re-bases each imported algorithm onto the core's live
  template before saving, so a V2 file exported from an older core imports with
  the connected core's current argument set (the file's explicit values applied
  on top). Verified live: a V2 import is `Templated … from the core's
  current-version defaults`, lands the full 85-argument set, and `START`s with no
  error. The V2 parser also now reads either `argsJson` or `args` from a bundled
  template, fixing a pre-existing offline-import failure.

The bundled template file remains only as an offline / not-yet-connected
fallback; when connected, the client always prefers the core's own defaults.

### MoonTrader 0.7.24554 new-feature surfacing

* **Shot Detect algorithm** — `SHOT_DETECT` added to the `mt_algos_create`
  `algo_type` enumerations (registry, CLI usage, error text, README) **and the
  MCP argument builder** (it was previously accepted everywhere except the
  `mt_algos_create` dispatcher, which silently dropped it); the new
  `SHOT_DETECT_ORDER_BEHAVIOR` / `SHOT_DETECT_BUFFER_TYPE` argument types now
  render as `enum` (not `complex`) in `mt_algos_config`; and the `mt_algos_verify`
  silent-init (BUG13) carve-out now exempts `SHOT_DETECT` group parents the same
  way it exempts SHOTS scanners.
* **Risk Limit** — `mt_core_license` now surfaces the per-account license caps
  added in 0.7.24554: `ManualOrderLimits`, `AlgoOrderLimits`, the balance-limit
  policy (`BalanceLimitInfo`: percent/fixed/asset), and `ExchangeUID`.
* **Wire-version handshake guard** — the client pins an expected core build
  (`CoreStatusStore.ExpectedCoreBuild`, bumped with the vendor DLL) and compares
  it to the connected core's reported `buildVersion` on the initial status
  update. `mt_core_license` reports `BuildVersionMatch` and `mt_core_health`
  raises a warning on mismatch, since a build skew means struct layouts can
  silently disagree. buildVersion is serialized ahead of the changed
  CoreStatusData fields, so it reads correctly even under skew.
* Reference Price for the Averages algorithm (`priceDistanceType` /
  `klineInterval`) remains reachable via the `algos config set
  algorithmParameters` escape hatch; a first-class set path + template default
  are deferred pending a live-confirmed default.

### Vendor upgrade to MoonTrader 0.7.24554

* **Bumped the vendored protocol stack to MTCore 0.7.24554** —
  `lib/MTShared.dll` and `lib/LiteNetLib.dll` (LiteNetLib v2.1.2.0; the new
  MTShared requires its `OnNtpResponse` entrypoint) refreshed together, and
  `scripts/fetch_vendor_libs.py` `VENDOR_VERSION` bumped to `724554`. These must
  move in lockstep with the core — mixing a 723902 client DLL with a 724554 core
  silently mis-reads several wire structs.
* **Auto-stops rewritten onto the new AUTO_STOP request/event subsystem.**
  0.7.24554 removed the `AutoStopAlgorithmData` type and the
  `AutoStopAlgorithm.Balance.Filters` settings-blob model that
  `mt_autostops_*` wrote to (the model that PR #41 had aligned to the old
  vendor shape). Balance auto-stops are now read from a live AUTO_STOP
  subscription snapshot (`AutoStopStore`, fed by `AutoStopListEvent` +
  incremental Added/Updated/Removed events) and mutated via
  `AUTO_STOP_REQUEST` (Add/Update/Run/Stop/Remove) carrying the real
  `AutoStopOnBalanceData`. `mt_autostops_add`/`edit` field set follows the
  new type: `max_loss` (maxLoss), `name`, `market`, `asset`, `keywords`
  (+`exclude_keywords`), `panic_sell` (panicSellIfTriggered); the removed
  filter_type/source_type/timeframe/comment fields are gone. `start`/`stop`/
  `edit`/`delete` index args are positions in the `mt_autostops_list`
  snapshot. `baseline` and `reports` are unchanged (they ride the surviving
  AUTO_STOPS_ALGORITHM family).

### Build

* **Linux test runs can now load the vendor assembly.** The committed
  `lib/MTShared.dll` carries PE Machine=ARM64 (Apple Silicon hosts load
  it natively), which the CLR on linux-x64 rejects during probing — the
  unit tests that construct vendor wire types failed on Linux CI with
  `FileNotFoundException`. The patch script now takes `--machine
  x64|arm64`, and Linux builds flip the *build-output* copy back to x64
  post-build (the committed file is never modified). The test project's
  vendor reference also uses a cross-platform path and explicit
  copy-local, fixing the DLL missing from the Linux test output
  entirely.

### Snapshot freshness (issue #40)

* **`mt_algos_snapshot` no longer serves a possibly-stale cache.** The
  long-lived algorithms subscription does not always deliver an initial
  snapshot, so on a quiet or freshly-connected profile the snapshot tool
  could return empty/stale data unless `mt_algos_list` happened to run
  first. The handler now pulls a fresh algorithm read per connected
  profile (the same transient-subscribe prime the list path uses) and
  reports per-profile freshness metadata: `source` (`fresh`|`cache`),
  `age_ms`, and `last_update`. `captured_at` remains the serialization
  timestamp and is documented as such. `mt_algos_group_by_name` gets the
  same cold-cache prime so lookups on quiet profiles no longer yield
  false not-found.

### Display-name completeness (issue #15)

* **`algos search` / `mt_algos_search`** now resolve the display name
  through the same `info parameter → description → name` priority the
  other algorithm list views use (synthetic auto-generated names
  filtered), and carry the raw on-wire name in a separate `CoreName`
  field — the last list-shaped surface that still emitted the raw
  synthetic name.

### Report field completeness (issue #17)

* **`mt_reports_trades` per-trade JSON records and the CSV exports**
  (`mt_reports_export`, `mt_reports_fleet_export`, `reports export`) now
  carry `AlgoInfo` (operator-set algorithm label), `OrderComment`,
  `OrderOpenByComment`, and a composite `AlgoSource` in the
  `{signature}: {info|openComment|name}` form (blank/`00` signatures
  normalized to `Manual`). The per-trade JSON records additionally gain
  `DistanceAtOrder` (previously only present in the opt-in `--metrics`
  context and the CSV). Regression tests pin the new CSV columns, row
  values, and the `AlgoSource` fallback chain.

### V2 import throughput (issue #14)

* **`mt_import_v2` no longer serializes one blocking acknowledgement
  round-trip per algorithm** (~20s each on cores that throttle
  notification replies — a 26-algo package took ~8 minutes). Algorithm
  creates are now queued fire-and-forget with light pacing, then a
  verification pass polls a fresh algorithm snapshot until every queued
  create is observed on the core (or a bounded budget elapses). The
  result reports `queued` per algo plus a `Verification: X/N queued
  algos observed on Core` summary, so success now reflects on-core
  creation rather than per-send acknowledgements. Group creation still
  uses the acknowledged path (the server-assigned group id is needed for
  remapping).

### Order cache correctness (issue #36)

* **Order-list batches now merge into the cache instead of replacing it.**
  MTCore delivers `UDS_ORDER_LIST_RESULT` as an incremental batch of order
  states (frequently one order per message), matching the official
  client's handling; the previous treat-as-full-snapshot logic cleared
  every cached order for the market type on each batch, which collapsed
  the active-order count to 0/1 between fuller batches — most visibly on
  venues that fragment their batches (Bybit/OKX).
* **Terminal orders are evicted from the active cache** (a long-lived
  session no longer accumulates every order it has ever seen). A bounded
  window of recent terminal snapshots is kept so
  `mt_account_orders`/`mt_orders_list` with `show_all` still return
  recent closed orders; fills also persist in the recent-executions ring
  and the reports store.
* **Order tools force a fresh read before reporting.** `mt_orders_list`,
  `mt_orders_cancel`/`_cancel_all`/`_place`/`_move`/`_update_tpsl`,
  `mt_account_orders`, `mt_account_summary`, `mt_fleet_balances`/
  `_summary`, and the core dashboard now refresh the order cache via a
  transient read first, and "no fresh order data received" is reported
  distinctly from "no active orders".
* **Order attribution:** each order/execution row now carries
  `OrderSource` (`ALGORITHM` / `MANUAL` / `TPSL` / `UNKNOWN`) and
  `DerivedAlgoSignature` — the algo signature recovered from the
  client-order-id when the wire's own signature field is blank.

### Leverage info

* **New `mt_exchange_leverage_info` tool** (CLI: `exchange leverage-info`,
  aliases `leverage` / `get-leverage`): surfaces configured/effective
  leverage per leverage type (Cross / IsolatedNet / IsolatedLong /
  IsolatedShort), max leverage, and risk-limit data for a symbol from
  MTCore's `LeverageInfoUpdateData` cache — no open position required.
  Each call primes the cache via a transient fresh read; open-position
  leverage is kept only as a fallback source.
* `mt_exchange_leverage_brackets` is now a compatibility alias backed by
  the same cache (bracket-tier tables are still not modelled as separate
  rows by the shared library). MCP tool catalog: 260 → 261.

### Autostops schema fix (issue #34)

* **`mt_autostops_*` / `autostops` now read and write the real
  `AutoStopAlgorithmData[]` array shape** under
  `AutoStopAlgorithm.Balance.Filters`, replacing the previous
  client-invented `{isEnabled, Values:[...]}` wrapper that crashed the
  official UI's balance-autostops panel on deserialize and meant filters
  written by this client never armed on the core. Field mapping:
  `max_loss` → `minMargin`, `symbols` → `symbolFilter`, `quotes`/`asset` →
  `asset`, `pause_algo` → `panicIfTriggered`, `timeframe_ms` → the
  timeframe enum (snapped to the nearest bucket), `enabled` → `isRunning`.
* `value_max` / `is_range` are removed from the `mt_autostops_add`/`_edit`
  schemas (the real type has no range concept); passing the old CLI flags
  now returns an explanatory error. New optional fields: `info`, `asset`,
  `algorithm_comment`, `report_comment`.
* The "master switch" concept is gone — `mt_autostops_start`/`_stop`
  without an index now enable/disable **all** filters.
* Settings blobs still holding the legacy wrapper are detected and
  reported as an explicit error on every mutating subcommand (no silent
  rewrite). Remediation for affected profiles: reset the
  `AutoStopAlgorithm.Balance.Filters` key to `[]` via `mt_settings_set`.
* Regression tests round-trip a real `AutoStopAlgorithmData` through the
  parser and pin the legacy-wrapper rejection.

### Algos lifecycle refresh

* **`mt_algos_start`/`mt_algos_stop` request wire-shape** now mirrors the
  vendor request shape: the request is built via `new AlgorithmData() +
  Deserialize(Serialize())` instead of the shared-library copy constructor,
  so collection fields land in the on-wire normal form. Necessary but not
  sufficient for the template-derived-NRE case; durable persistence-side
  fix queued separately.
* **SHOTS-group verification carve-out.** The start-time silent-init
  heuristic in `EvaluateVerification` now excludes signature=SG /
  groupType=SHOTS algorithms whose parent row legitimately stays
  symbol-less while child markets run beneath. Clears the
  silent-init-suspected false-flag on every Shots Group START.
* **Dual-name template support.** Build output ships
  `templates/algoConfigs.json` under both `algorithms.json` (canonical)
  and the legacy `algoConfigs.json` names. `mt_import_templates` and the
  algo-create fallback (`AlgosCommand.FindAlgoTemplate`) search both
  filenames under each of `<app-dir>` / `~/Documents/` / `<tmp>`.

### TPSL lifecycle

* **`ForceRefreshTPSL` sibling of `ForceRefreshAlgos` / `ForceRefreshAccount`.**
  Mirrors the vendor `GetTPSLInfoListData` shape: open a transient
  `SendAlgorithmTPSLsSubscribe` on every read, take the first list,
  unsubscribe in finally. Wired into `mt_tpsl_list`,
  `mt_tpsl_cancel_many`, `mt_tpsl_split_many`, `mt_tpsl_panic_many` —
  callers no longer need an explicit `mt_tpsl_subscribe` first.

### Core

* **`mt_core_advanced_restart`** — new composite restart tool. Combines
  `--update` / `--clear-orders` / `--clear-archive` in a single restart
  cycle (vendor `CommandAdvancedRestart` payload: one
  `CoreServiceControllerData` with a `CoreServiceCommand` HashSet).
  Saves the two-restart workaround when a wedge requires both feed
  recovery and archive clearing.

### Registry

* `mt_reports_trades` `market` filter doc now mentions MARGIN and the
  vendor `[SPOT, FUTURES, MARGIN]` empty-list default. Wire shape
  unchanged.

### Notes

* MCP tool catalog: 259 → 260.

### Added

* Algorithm-request path now waits on a `TaskCompletionSource` queue and
  signals on the notification subscription, matching the MTCore 0.7.23902
  push model. Previously `SendAlgorithmRequest` / `SendAlgorithmListRequest`
  expected the response on the inline send callback, which the newer MTCore
  no longer invokes — every algorithm-management tool call blocked until its
  timeout even though the response arrived on the wire within tens of
  milliseconds. The wrapper enqueues a TCS, fires the request, and blocks
  until the notification dispatcher signals it.
* `scripts/fetch_vendor_libs.py` — downloads `MTShared.dll` and
  `LiteNetLib.dll` for the host runtime identifier from the public MoonTrader
  CDN (`https://cdn3.moontrader.com/beta/<channel>/`), verifies the SHA-256
  against the vendor-published `version.txt` manifest, extracts both DLLs
  into `lib/<rid>/`, and applies the PE Machine-field flip (x64 → ARM64) on
  `osx-arm64`. Caches the tarball under `lib/.cache/` so subsequent builds
  are offline. Supported RIDs: `osx-arm64`, `osx-x64`, `linux-x64`,
  `linux-arm64`.
* MSBuild target `FetchVendorLibs` (in `MTTextClient.csproj`) auto-runs the
  fetch script before reference resolution when no vendor lib is present,
  or when `-p:FetchVendorLibs=true` is passed to refresh. The csproj
  resolves the references in the order `lib/MTShared.dll` →
  `lib/<rid>/MTShared.dll` (legacy baseline wins; RID copy is the
  fallback).
* `tests/MTTextClient.Tests/` — xUnit + FluentAssertions test project.
  PR-gate CI runs `Category=Static|Category=Unit` on every PR (Linux +
  macOS arm64, no MTCore subprocess). Smoke + LiveTrade run in
  `.github/workflows/testing-environment.yml` against a real bench MTCore
  (manual dispatch, gated by `MTC_TESTING_ENV=1`).
* `tests/MTTextClient.Tests/_expected/tools.minimum.json` — locked tool
  catalog baseline. Static tests fail if any baseline tool disappears or
  loses a required arg.
* `tests/MTTextClient.Tests/Static/ConfirmGateStaticTests.cs` — declarative
  audit of which tools must declare `confirm` in `inputSchema.required`.
  Catches regressions on the destructive-action gate at PR time.

### Changed

* Repo-wide sanitisation sweep over committed artefacts (code comments,
  generated registry description strings, tests + their filenames, bench
  scripts, CI configs, CHANGELOG, docs): removed local filesystem paths,
  role-term terminology, internal staging labels, and internal identifiers.
  README's autogenerated tool table was regenerated.
* `bench/{start,stop,status}_all_cores.sh` are now data-driven — read
  license ids, profile names, ports, and exchange labels from
  `$BENCH_ROOT/bench.conf` or per-slot environment variables, instead of
  embedding values in the script. See `bench/README.md`.
* `tests/` — `StageN<X>Tests.cs` files renamed to behaviour-described
  filenames (e.g. `AutoStopsCrudSmokeTests`, `AlgosClipboardImportSmokeTests`).
  Test classes renamed to match.
* `lib/` — vendor `MTShared.dll` / `LiteNetLib.dll` resolution is now
  per-RID with a download-at-build helper (see Added). The previous
  `PatchMTSharedArm64` post-build target is removed; the patch step is
  built into the fetch script and only runs at vendor-fetch time on
  `osx-arm64`.

### Removed

* Dated internal-process artefacts under `docs/` (validation-campaign
  notes, PR-readiness audits, test-foundation transition notes).

### Build

* `dotnet build MTTextClient.sln -c Release` — 0 errors.
* `dotnet build MTTextClient.sln -c Release -p:VendorOffline=true` — 0 errors.
* `dotnet test tests/MTTextClient.Tests -c Release --filter "Category=Static|Category=Unit"` — 2460 / 2460 pass.
* Windows Server 2022 Standard Evaluation x64 (SDK 8.0.428, clean QEMU VM):
  `restore` 0, `build -c Release` 0, Static + Unit 2460 / 2460 pass.
* macOS 27.2.1 arm64 (Apple Silicon, SDK 10.0.201): Static + Unit
  2460 / 2460 pass.
* Linux arm64 container (`mcr.microsoft.com/dotnet/sdk:8.0` on Apple Silicon):
  Static + Unit 2460 / 2460 pass.
* Tool count: **265** published via `tools/list` (54 confirmation-gated).

### Known limits

* TPSL split is intentionally unavailable: no connected build has a recorded
  positive case, so the guard withholds it.
* Vendor-reply classification is text-based. A reply that cannot be classified
  with certainty is reported `unconfirmed`; that is conservative, not proof
  that the action failed.
* Scripted-Core replies cover the outcome and read-back paths. Live Core
  0.7.25589 was exercised read-only: connect, status, license, balances,
  positions, 36 active orders (0 dropped rows), an empty TPSL book, two
  liquidation reports and two stopped algorithms. Its trade-pair snapshot
  arrived in three segments (3752, 4710, 4742 pairs); a safe
  `orders close-all --confirm` on the flat account returned
  `No open positions.` The live order/position-changing write paths were not
  exercised in this release pass.
* A single `tpsl panic` now forces a fresh TPSL book before binding the id, but
  no live panic was performed. Its independent close read is covered by
  scripted replies, not by a live position closure.
* Every single write whose reply is the literal "response timed out" now
  returns `unconfirmed`; `orders place` is the only site that may upgrade a
  timeout to Ok, and only after its fresh order readback finds the new
  `clientOrderId` in the active book. A timeout with a negative readback stays
  `unconfirmed`.
* Bulk `cancel-all`, `close-all` and import group creation no longer return Ok
  when every row timed out or failed: all-timeout is `unconfirmed`,
  all-rejected is `bulk_failed`, and a mixed result is `PARTIAL` with the
  applied/timed-out/rejected counts. A bulk work-list read that does not arrive
  is `read_failed`, never an empty success. Import row verification is
  observational: it reports how many queued algorithms were seen, not that the
  venue accepted every row.
* TPSL disappearance is no longer independent proof that a position closed.
  Panic requires a fresh account read with no matching open position; an open
  match or a failed read is `UNCONFIRMED`. This classification is tested against
  scripted replies, not against a live venue close.
* The segmented TPSL/account snapshot has no explicit last-segment marker. A
  settled read is only used for presence or change evidence; absence needs two
  consecutive settled reads with an identical sorted id set. A complete
  multi-segment snapshot is therefore not proven by the client, only made
  fail-closed for the absence claims it makes.
* The confirmation model has three tiers across 265 tools:
  - 54 registry-gated: `confirm` is in `inputSchema.required`, so ConfirmGate
    refuses the call before dispatch.
  - 18 command-level: `confirm` is an optional schema property and the REPL
    command checks it itself, so ConfirmGate never sees it
    (`mt_algos_copy`, `mt_config_import_algos`, `mt_config_restore`,
    `mt_fund_transfer`, `mt_import_v2`, `mt_import_add_numeric`,
    `mt_orders_cancel`, `mt_orders_cancel_all`, `mt_orders_change_margin`,
    `mt_orders_close`, `mt_orders_close_all`, `mt_orders_move`,
    `mt_orders_panic_sell`, `mt_orders_place`, `mt_orders_set_leverage`,
    `mt_orders_set_margin_type`, `mt_orders_set_position_mode`,
    `mt_orders_transfer`).
  - 193 without a confirm property: no confirmation flag exists on the wire.
    This tier was not audited for mutation; the absence of a confirm property
    is not evidence that a tool is read-only. Known writers in it include
    `mt_algos_batch_start/stop`, `mt_triggers_save/delete/start/stop`,
    `mt_triggers_start_all/stop_all`, `mt_orders_join/split/move_batch`,
    `mt_vault_store_profile` and `mt_algos_tpsl_change`.
  `mt_orders_split` and `mt_orders_join` have no order-level guard. See
  `docs/tool-contracts.md`.
* MCP required-argument validation now runs before every dispatch branch, so
  internal tools answer the same `-32602 Missing required argument: …`
  envelope as CLI tools. Visible contract change: `mt_config_restore` with no
  `path` answers `-32602` instead of a body-level `invalid_snapshot`, and
  `mt_config_import_algos` now declares `path` required, so its handler's
  "path is required" body is replaced by the same `-32602` envelope.
  `mt_config_snapshot` declares no required arguments and keeps its
  body-level error.
* `settings profile-get` resolves the requested profile name against the
  canonical name Core reported before sending, so a case-only variant no
  longer meets Core's "non-current profile" rejection. With an empty store the
  command issues one extra read-only settings request (10 s default timeout)
  and ignores its result; if that fetch fails, the caller's name is sent
  unchanged.
* The 54 registry-gated tools include one placeholder:
  `mt_watchdog_token_update` gates a handler that answers
  `not_implemented`, and `mt_watchdog_status` is advertised with no confirm
  property and answers `not_implemented` too.
* Limits recorded, not fixed, by this pass: the 18 command-level confirm
  checks have classification tests but no end-to-end wire proof that an
  absent/false confirm sends nothing; builder-null arguments still surface as
  `-32602 Unknown tool` (`mt_algos_batch_start` without `all_servers`,
  `mt_fleet_batch_connect` with an empty profiles list); event-branch bodies
  still wrap with `isError:false`; and `mt_algos_tpsl_change` has no confirm
  property and defaults every omitted field to off, so `{}` sends TP/SL off.
* Margin type, position mode and account transfer classify Core's text reply.
  A real success whose reply cannot be classified is reported `unconfirmed`,
  not `success`.
* Fleet export and fleet store return Ok when at least one profile produced
  readable rows, even if other profiles timed out or were all-unreadable; the
  result and summary carry the per-profile empty, unreadable and timed-out
  sets. They fail only when no profile produced readable rows and at least
  one timed out or was all-unreadable; an authoritative all-empty fleet is a
  successful no-op.
* `BouncyCastle.Cryptography` 2.7.0 replaces 2.0.0, clearing advisory NU1902.
  The 2.x line keeps the assembly identity at 2.0.0.0; the pin test reads
  `AssemblyInformationalVersion` / `ProductVersion` instead.
* Windows: the win-x64 build and the Static + Unit gate ran on a clean
  Windows Server 2022 Standard Evaluation x64 VM (SDK 8.0.428): 2460 / 2460
  pass. Windows runtime behavior outside that suite is not verified by this
  run. macOS arm64 was exercised on an Apple Silicon host, and Linux arm64 in
  a container on the same host; the Linux/macOS suites are not a substitute
  for Windows runtime behavior. Any platform result outside those runs is
  unverified.

---

## 0.9.0 — 2026-05-05

### Added

* `mt_account_balance`, `mt_account_orders`, `mt_account_positions` — optional
  `show_all` boolean to include dust / archived / closed rows that the CLI
  previously surfaced via the `-all` flag.
* `mt_account_executions` — optional `count` integer to override the default
  tail size (mirrors `account executions <n>` in the REPL).
* `mt_exchange_ticker24` — optional `market_type` of `FUTURES` or `SPOT`;
  garbage values are silently ignored, control characters are stripped at
  the gateway sanitizer.
* `algos list`, `algos list-all`, `algos list-grouped`, `algos info` —
  additional `CoreName` field carrying the raw on-wire algorithm name
  alongside the human-readable `name`.
* MCP gateway now enforces `inputSchema.required` at the JSON-RPC boundary
  with a `-32602` error that names the missing field.
* `inputSchema.required` for `mt_fleet_batch_connect.profiles` is now
  declared (server-side enforcement closes the previously silent omission).
* JSON-RPC error envelopes echo the original request `id` so async batches
  can reconcile failures.
* `mt_profile_settings_get` now propagates underlying core failure markers
  instead of returning `success:true` with an empty payload.

### Changed

* `algos list` and friends now resolve display name in priority order
  `info parameter` → `description` → `name`, with synthetic
  `mt-algo-XXXXXX` values filtered out so user-set labels surface
  consistently.
* V2 import remap (`Commands/ImportCommand.cs` and `MCP/McpServer.cs`) no
  longer skips entries whose `groupID` happens to be `0`. Algorithms
  belonging to a `GROUP_START 0` block now retain their group binding on
  the destination core.

### Fixed

* Silent ungrouped-import data corruption when V2 bundles contained a
  `GROUP_START 0` block.
* `algos list` output hiding user-set labels behind the synthetic
  `mt-algo-XXXXXX` name.
* MCP wrappers offering no way to access dust balances, archived orders,
  closed positions, custom execution tails, or the FUTURES/SPOT side of a
  24h ticker.

### Build

* `dotnet build -c Release` — 0 warnings, 0 errors.
* Tool count: **206** published via `tools/list`.

---

## 0.8.0 — 2026-05-04

### Added

* 18 previously unregistered MCP commands wired up: AutoStops, Blacklist,
  TPSL, Performance, Notifications, MarketData, Alerts, Profiling, Triggers,
  LiveMarkets, AutoBuy, GraphTool, Signals, Dust, Deposit, Funding,
  BuyApiLimit, Help. Tool count rose from 188 to 206.
* `mt_status` now reports `STALE` for connections idle longer than 60 s
  on the UDP heartbeat, instead of rendering them as healthy.
* Synchronous post-restart probe on `mt_core_restart`,
  `mt_core_restart_update`, `mt_core_clear_orders`. Calls wait up to 12 s
  for the core to come back and report real success/failure.
* `confirm=true` is now required for every destructive tool:
  `mt_algos_delete*`, `mt_orders_cancel*`, `mt_orders_close*`,
  `mt_algos_start_all`, `mt_algos_stop_all`, `mt_fleet_disconnect`,
  `mt_core_restart*`, `mt_core_clear_orders`.
* MCP gateway argument sanitizer rejects `\r` / `\n` and malformed `profile`
  values with `-32602` before they can reach the REPL dispatcher.
* `OutputManager.RenderTable` is null-safe — null elements degrade to
  `<null>` placeholder instead of NRE.
* Vault `HttpClient` honours `VAULT_HTTP_TIMEOUT_SEC` (clamped 1–120,
  default 10 s) instead of the .NET default 100 s.
* Blacklist storage rewritten to typed JSON objects
  (`MarketTypes`, `Quotes`, `Symbols`); typed reads stop the previous
  silent CSV corruption of MTCore risk-management config.
* `CircuitBreaker` state transitions now use compare-and-swap; phantom
  trip-count inflation under concurrent failures resolved.
* `profiles.json` is written atomically at mode `0600`; parent
  `~/.config/mt-textclient/` is created at mode `0700`. Existing files are
  auto-tightened on load with a warning.

### Changed

* `V2FormatParser.HasBalancedBraces` is now quote-aware so imported algo
  groups containing `{` inside string values no longer silently corrupt.
* `mt_algos_delete` / `mt_algos_delete_group` are now idempotent: deleting
  an already-absent id returns `ok` instead of failing.

### Fixed

* `Unknown command` failure for 18 MCP tool families that were missing
  from `McpServer.InitializeCommands` (the registration was a hand-edited
  subset of the REPL list).
* CORS-permissive sample command in the dashboard docs is now flagged as
  a development-only setting.

---

For pre-0.8.0 history, see the merged PR list on GitHub.
