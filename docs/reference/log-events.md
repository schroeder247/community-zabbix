<!--
This Source Code Form is subject to the terms of the Mozilla Public
License, v. 2.0. If a copy of the MPL was not distributed with this
file, You can obtain one at https://mozilla.org/MPL/2.0/.
SPDX-FileCopyrightText: 2026 Community Zabbix contributors
SPDX-License-Identifier: MPL-2.0
-->

# Log events

Every event the client libraries log, by package. An event's id, level, and name stay with it, so a query or an alert can match on
the id. [Alert on log events](../sdk/15-telemetry.md#alert-on-log-events) has the layers the ids belong to, and
[Turn on logging](troubleshooting.md#turn-on-logging) shows how to see the events at `Debug`.

- **Alert** in the last column marks an event worth an alert by itself. Every event at `Error` has it. Watch a `Warning` without
  it only when it repeats.
- At `Debug`, a failure is the caller's: the code that made the call gets the exception and decides what it means.
- A reason in the server's own words, and a key that can hold a secret, are written only where redaction is set up:
  [Redact logs](../sdk/15-telemetry.md#redact-logs).
- A number that is missing from a block isn't used.

The PowerShell modules write their own events, 14000 to 14305:
[Agent and proxy sessions in PowerShell](troubleshooting.md#agent-and-proxy-sessions-in-powershell).

## Community.Zabbix.Wire

Sends (10xx), the exchange under them (11xx), checks asked of an agent (12xx), and requests to the server (13xx). See
[The wire client](../sdk/05-wire-client.md).

| Id | Level | Name | What it means | What to do |
| --- | --- | --- | --- | --- |
| 1000 | Debug | `SenderSending` | A batch of values is about to be sent. | Nothing. |
| 1001 | Debug | `SenderSent` | A batch was taken. The counts are the ones the server answered. | Nothing. Read the counts from the sender's metrics. |
| 1002 | Warning | `SenderReportedFailures` | The server or proxy took the batch and counted some of its values as failed: an unknown host or key, a wrong item type, or an address the item doesn't allow. | **Alert.** Compare the host and key with the item, and check its type and `Allowed hosts`. |
| 1003 | Debug | `SenderFailed` | A send failed. The caller gets the exception. | Handle the exception where you send. |
| 1007 | Warning | `SenderRefused` | The server answered a batch with something other than success. None of its values were taken. | Read the response and the reason on the exception, and correct what it names. |
| 1008 | Debug | `SenderRedirected` | A proxy group answered that the host belongs to another proxy, and this exchange doesn't follow redirects. Nothing was taken. | Send to the address the exception names, or to the proxy that holds the host. |
| 1009 | Debug | `SenderStopped` | A send of several frames stopped at one that failed, after earlier frames were taken. | Send only the values the result says weren't confirmed. |
| 1100 | Debug | `FrameSending` | A frame is about to be written to a server, proxy, or agent. | Nothing. |
| 1101 | Debug | `FrameReceived` | A reply frame was read. | Nothing. |
| 1102 | Warning | `NodeFailed` | A node couldn't be connected, or its handshake failed. The next node of the list is tried, and is asked first from then on. | **Alert.** Check the node that failed: the exchange itself may have succeeded on another one. |
| 1103 | Warning | `TlsPeerRefused` | The peer's TLS certificate or pre-shared key was refused. The reason names the check. | Correct the certificate authority, the issuer or subject pin, or the identity and key. |
| 1104 | Debug | `FrameRefused` | A reply wasn't a frame the client accepts. | Handle the exception where you make the call, and check that the address is a Zabbix component's. |
| 1105 | Debug | `DeadlineExpired` | The exchange passed its deadline, and the connection was closed. | Raise `Connection:Timeout` if the peer is slow rather than away. |
| 1106 | Debug | `ExchangeFailed` | The exchange failed after the request was written. It isn't sent again, because the peer may have acted on it, and the next exchange starts at the next node. | Handle the exception where you make the call. |
| 1107 | Debug | `NotificationSent` | A message that expects no reply, such as a heartbeat, was sent. | Nothing. |
| 1108 | Debug | `NotificationAnswered` | A message that expects no reply was answered with something that isn't a redirect. It's ignored. | Nothing. |
| 1109 | Information | `Redirected` | A proxy group moved the host to another proxy. The request goes there once, and that proxy is asked first from then on. | Nothing. |
| 1110 | Information | `RedirectReset` | The node took its redirect back. It goes behind the other nodes, and the request is sent again. | Nothing. |
| 1111 | Debug | `RedirectRefused` | A redirect wasn't followed: it was the second in one exchange, or older than the one already followed. Nothing was taken. | Handle the exception where you make the call. |
| 1112 | Debug | `NotifyRedirectNotOffered` | No redirect came after a message that expects no reply: the peer closed, the deadline passed, or the bytes weren't a frame. | Nothing. The message itself was sent. |
| 1200 | Debug | `GetterAnswered` | An agent answered a check. | Nothing. |
| 1201 | Debug | `GetterFailed` | An agent couldn't be asked. The caller gets the exception. | Handle the exception where you ask. |
| 1202 | Warning | `GetterRefused` | An agent refused the whole request, not one key. | Read the reason in the exception's `Error`. |
| 1300 | Debug | `ServerWireAnswered` | The server answered a request such as its status or queue. | Nothing. |
| 1301 | Warning | `ServerWireRefused` | The server refused such a request. The caller gets `ZabbixServerRefusedException`. | Read the reason: a token that isn't valid, or a user without the right to ask. |
| 1302 | Debug | `ServerWireFailed` | The exchange failed: no reply, a reply of another shape, or a broken connection. The caller gets the exception. | Handle the exception where you ask. |

## Community.Zabbix.Agent

The stores (20xx and 21xx), an agent's sources and meters (30xx), the send loop (31xx), the active agent (32xx), and the start and
stop of an agent or proxy (33xx). See [Agents](../sdk/07-agents.md).

| Id | Level | Name | What it means | What to do |
| --- | --- | --- | --- | --- |
| 2000 | Error | `StoragePumpFaulted` | A store's backend failed on an open, a write, or a read. The store's loop goes on, and whoever waited on the operation gets the failure. | **Alert.** Check the disk or the database the store writes to. |
| 2001 | Warning | `SegmentDamaged` | A file store found bytes that aren't a whole commit, and passed over them: a crash cut the last one short, or the file is damaged. It keeps the rest of the file. | **Alert.** One event after a crash is expected. Check the disk if it repeats. |
| 2002 | Information | `StorageSpilled` | A hybrid store's memory is nearly full, or its oldest record waited too long. Records go through the durable store from here on. | Nothing once. If it stays there, the destination is slower than the values arrive. |
| 2003 | Information | `StorageReturned` | A hybrid store's durable part is empty again, and records stay in memory. | Nothing. |
| 2004 | Error | `StorageNotSaved` | A hybrid store was disposed and couldn't save what its memory held. Those records are lost. | **Alert.** Check the disk or the database the store writes to. |
| 2100 | Warning | `StorageDropping` | A store isn't keeping records. It's logged at the 1st, 10th, 100th, … drop for each reason, and the `zabbix.store.dropped` counter has the exact count. | **Alert.** Restore the destination, or raise the store's limits. |
| 3000 | Information | `AgentStarted` | An agent started, with its number of sources. | Nothing. |
| 3001 | Debug | `AgentSourcesDrained` | Every source ended, so the store is completed and the send loop can drain it. | Nothing. |
| 3002 | Error | `AgentSourceFailed` | One of the agent's sources threw and ended. The others go on. | **Alert.** Correct the source, and restart the agent: the source isn't started again. |
| 3003 | Error | `AgentLoopFaulted` | One pass of an agent's loop threw something it doesn't expect. A refresh asks again at its next turn, a round of checks loses the values it hadn't collected, and a send loop stops. | **Alert.** Restart the agent if its send loop stopped, and report the exception. |
| 3004 | Debug | `PollStarted` | A poll started, with its interval. | Nothing. |
| 3005 | Error | `PollCycleFailed` | One cycle of a poll threw. Its tick is skipped and never retried, and the next one runs on time. | **Alert.** Correct what the poll's code throws. |
| 3006 | Warning | `PollDropping` | A poll collects faster than its reader takes, and drops records. It's logged at the 1st, 10th, 100th, … drop. | Poll less often, or take the values faster. |
| 3007 | Warning | `PollAbandoned` | A poll stopped with records its reader never took. They're lost. | Nothing at a planned stop, if the last values don't matter. |
| 3008 | Warning | `AgentAbandoned` | An agent stopped before it could write these values to its store. They're lost. | **Alert.** Raise `Send:DrainTimeout`, and check that the store takes writes. |
| 3011 | Warning | `MeterKeyInvalid` | An instrument's name, or the values of its tags, can't make an item key. Those measurements are left out. It's logged once for each instrument. | **Alert.** Change the instrument's name or the tag's values. |
| 3012 | Warning | `MeterSeriesLimitReached` | An instrument made as many series as its limit allows. Measurements with other tag values are dropped. It's logged once for each instrument. | **Alert.** Take a tag with many values off the instrument, or raise `Meters:MaxSeriesPerInstrument` or the instrument's `MaxSeries`. |
| 3013 | Warning | `MeterTagsUnordered` | An instrument's measurements carry tags its order doesn't name, or differing sets of tags, so the parameters of its keys differ. It's logged once for each instrument. | **Alert.** Set the order of its tags in `Meters:Instruments:{name}:Tags`. |
| 3014 | Warning | `MeterKeyTaken` | Two meters have an instrument whose keys are the same, since a key doesn't hold its meter's name. The second is left out. | **Alert.** Rename one of the instruments. |
| 3015 | Warning | `MeterMacrosClash` | The tags of an instrument don't make distinct discovery macros. It's left out of `dotnet.meter.discovery`, and its keys still answer. It's logged once for each instrument. | **Alert.** Rename one of the tags. |
| 3016 | Warning | `MeterHostMissing` | A push agent has meter values to send and no host to send them for. It sends none of them. It's logged once for each agent. | **Alert.** Set the agent's `HostName`. |
| 3017 | Debug | `MeterInstrumentListened` | The agent reads an instrument that a metrics rule enabled. | Nothing. |
| 3018 | Debug | `MeterInstrumentReleased` | The agent stopped reading an instrument: its meter was disposed, or the rule that enabled it was removed. | Nothing. |
| 3019 | Warning | `MeterObserveFaulted` | The callback of an observable instrument threw. The agent read the others, and the next read asks this one again. It's logged at the 1st, 10th, 100th, … failure. | Correct the callback. |
| 3100 | Warning | `DeliveryFaulted` | A delivery threw instead of answering. The batch is kept and retried, and nothing is lost. | Nothing once. If it repeats, correct what the destination throws. |
| 3101 | Information | `DeliveryHeld` | The destination paused uploads. The batch is held, not failed. | See 3206. |
| 3102 | Information | `DeliveryReturned` | The send loop stopped and gave undelivered values back to its source, which keeps them. | Nothing. |
| 3103 | Error | `DeliveryDefect` | A delivery threw on every attempt, and the failure isn't one of the exchange's: it's a defect in the delivery. The batch is dropped. | **Alert.** Correct what the destination's code throws. |
| 3104 | Warning | `DeliveryRetrying` | A batch wasn't acknowledged. The loop holds it and tries again after the delay it names. | Check the server if it goes on: the store fills meanwhile. |
| 3105 | Warning | `DeliveryRejected` | The destination refused a batch for good. It's dropped. | Look for the refusal logged before it, such as 1007. |
| 3106 | Warning | `DeliveryAbandoned` | The send loop stopped with values it could neither deliver nor give back within the drain time. They're lost. | Use a durable store, or raise `Send:DrainTimeout`. |
| 3107 | Warning | `SourceReleaseFaulted` | A source's reader threw when it was released after the stop, when nothing waited for it any longer. | Correct the source's clean-up code. |
| 3108 | Error | `DeliveryGivenUp` | A batch wasn't acknowledged, and the retry pipeline stopped: its `ShouldHandle` or `MaxRetryAttempts` says so. The batch is dropped. | **Alert.** Leave `Resilience:Upload:Retry:MaxRetryAttempts` at its default to keep the batch until it's taken. |
| 3200 | Information | `ActiveChecksReceived` | An active agent got its items from the server. | Nothing. |
| 3201 | Warning | `ActiveChecksRefused` | The server refused the request for items. `Status.LastRefusal` has its reason. | Check that the host exists, is enabled, and is monitored by the server or proxy the agent asks, and that its encryption matches. |
| 3202 | Warning | `ActiveChecksFailed` | The request for items didn't reach the server, or the reply wasn't readable. The agent keeps the items it holds. | Check the server's address and port if it repeats. |
| 3203 | Warning | `AgentDataRefused` | The server answered a batch of values with something other than success. The batch is kept and retried. | Read the reason, and check the host on the server. |
| 3204 | Warning | `HeartbeatFailed` | A heartbeat didn't reach the server. | Nothing once. If it repeats, check the connection to the server. |
| 3205 | Warning | `ItemDelayInvalid` | An item's update interval isn't one Zabbix's rules allow. The item is reported as not supported and isn't scheduled. | Correct the item's update interval on the server. |
| 3206 | Information | `UploadStateChanged` | The server paused or resumed the upload of history. | Nothing if it's short. While it's paused, the store fills. |
| 3207 | Debug | `CheckNotSupported` | An item has no handler, or its handler failed. The server is told the item isn't supported. | Add a handler for the key, or read the reason on the item. |
| 3208 | Warning | `ActiveChecksRepeatItem` | The list of items names one item more than once. The last one is used. | Nothing for the values. The server sent the list. |
| 3209 | Warning | `ClockSteppedBack` | The system's clock went back. The schedule of checks moves with it. | Check the host's time synchronization if it repeats. |
| 3210 | Debug | `CollectedAfterClose` | A check finished after the store closed, while the agent stopped. Its value isn't kept. | Nothing. |
| 3211 | Warning | `ItemHandlerFaulted` | An item's handler threw. The check is answered as not supported, with the exception's message, and is asked again on its schedule. It's logged once for each key's name. | Correct the handler. |
| 3212 | Information | `CommandReceived` | The server sent the agent a remote command. Only its id is logged, because its text can hold a secret. | Nothing, if you allow remote commands. |
| 3213 | Warning | `CommandResultLost` | A remote command's result didn't reach the server within the hour the agent offers it. | Check the connection to the server. The command did run. |
| 3214 | Warning | `CommandsDeferred` | More remote commands arrived than the agent queues: 64, or 1 MiB of text. The server repeats the rest in its next answer. | Check for a command that hangs, and for an unexpected number of commands. |
| 3300 | Debug | `ComponentStarted` | An agent or proxy started. | Nothing. |
| 3301 | Debug | `ComponentStartFailed` | An agent or proxy failed to start, and what had started is stopped. The caller gets the failure. | Handle the exception of the start. |
| 3302 | Error | `ComponentRollbackStopFailed` | After a failed start, a part that had started failed to stop. The start's failure is the one thrown. | **Alert.** Restart the process: the part may still hold its port or file. |
| 3303 | Debug | `ComponentStopped` | An agent or proxy stopped, with the number of phases that failed. | Nothing when the count is 0. |
| 3304 | Debug | `ComponentStopFailed` | One phase of a stop failed. The others still ran, and the caller gets the failure. | Handle the exception of the stop. |
| 3305 | Error | `ComponentDisposeStopFailed` | An agent or proxy failed to stop while it was disposed. | **Alert.** Stop the component before you dispose it, and read its exception. |

## Community.Zabbix.Sdk

Calls to the API (40xx), and the watchers and history reads of the object tree (50xx). See
[The API client](../sdk/02-api-client.md).

| Id | Level | Name | What it means | What to do |
| --- | --- | --- | --- | --- |
| 4000 | Debug | `Requesting` | A request is about to be sent. | Nothing. |
| 4001 | Warning | `ApiError` | The API answered with an error. The caller gets `ZabbixApiException`. | Read its `Kind` and `Message`. See [The API](troubleshooting.md#the-api). |
| 4002 | Debug | `Replied` | The API answered with a result, with the time it took. | Nothing. |
| 4003 | Debug | `Failed` | A call failed without an answer from the API: no reply in time, a reply that isn't JSON-RPC, a result that can't be read, or no login. The caller gets the exception. | Handle the exception where you make the call. |
| 4004 | Information | `SessionRenewing` | The server refused the session before it ran the method. The client logs in again and sends the call once more. | Nothing once. If it's frequent, raise the user's auto-logout time, or use an API token. |
| 4005 | Information | `ApiVersion` | The server's API version was read. | Nothing. |
| 4006 | Debug | `LoggedOut` | A disposed client ended its login session. | Nothing. |
| 4007 | Debug | `LogoutFailed` | A disposed client couldn't end its login session. The server expires it. | Nothing. |
| 5002 | Debug | `WatcherStarted` | A watcher started, with its interval. | Nothing. |
| 5003 | Warning | `WatcherTickFailed` | One tick of a watcher failed and was skipped. The next one reads from where the last good one ended, so nothing is lost. | Nothing once. If it repeats, check the API. |
| 5004 | Information | `WatcherStopped` | A watcher stopped: it was disposed, or its client was. | Nothing. |
| 5005 | Warning | `ItemKeyRefused` | An item's key isn't an item key the SDK can read. The item is left out, and the others are answered. | Correct the item's key on the server. |
| 5006 | Debug | `HistorySecondRead` | More values than one page holds came in a single second, so that second was read whole. | Nothing. |
| 5007 | Warning | `HistorySecondShrank` | A second read whole held fewer values than a page had already shown: the history changed during the read. | Read that time range again if you need every value. |
| 5008 | Warning | `HistoryRowsUnreadable` | Rows of history came back without a readable item id or time. They're left out. | Check what the server's history storage returns. |
| 5009 | Warning | `WatcherDropping` | A reader of a watcher is slower than the values arrive, and loses some. It's logged at the 1st, 10th, 100th, … drop. | Read faster, or raise the plan's `ZabbixWatchPlan.MaxItems`. |

## Community.Zabbix.Proxy

The listeners (60xx), the trapper (61xx), the passive agent (62xx), the connector endpoint (63xx), and the proxies (70xx). See
[Listeners](../sdk/12-listeners.md) and [Proxies](../sdk/11-proxies.md).

| Id | Level | Name | What it means | What to do |
| --- | --- | --- | --- | --- |
| 6000 | Information | `ListenerBound` | A listener is bound, with what it accepts and from whom. | Nothing. |
| 6001 | Information | `ListenerStopped` | A listener stopped and released its port. | Nothing. |
| 6002 | Warning | `ConnectionFailed` | A connection failed while it was served: the network, the TLS handshake, or the frame. It's logged once an hour for each peer and kind of failure. | Check the peer's encryption settings and the network between. |
| 6003 | Warning | `PeerRefused` | A connection was refused or cut before it was answered. It's logged once an hour for each peer and reason, and every one is counted. | **Alert.** Add the peer to `AllowedPeers` if it's yours, or raise the limit the reason names. |
| 6004 | Debug | `RequestHandled` | A request was answered. | Nothing. |
| 6005 | Error | `HandlerFaulted` | The listener's handler threw on a request. The peer was answered `failed`, and the request's work is lost. | **Alert.** Correct what the handler throws. |
| 6006 | Warning | `AllowedPeerUnresolved` | A name in the list of allowed peers didn't resolve. It matches nothing for this connection. | Correct the name or the DNS server, or use an address. |
| 6007 | Error | `HandlerFaultedLate` | A handler that ignored its deadline failed after the connection was released. Nobody was answered, and the request's work is lost. | **Alert.** Pass the cancellation token on in the handler, and correct what it throws. |
| 6008 | Warning | `AcceptFailed` | Accepting a connection failed. The listener waits up to a second and goes on. | Check the process's limit of open files if the count rises. |
| 6009 | Warning | `UnbindFailed` | The port couldn't be released after a synchronous disposal. It may stay bound until the process ends. | Dispose the listener asynchronously. |
| 6010 | Warning | `LoopbackSkipped` | One loopback address couldn't be bound, as on a host without IPv6. The listener goes on with the other. | Nothing, unless peers use that address. |
| 6011 | Debug | `NothingSent` | A peer connected and closed without sending anything, as a health probe does. | Nothing. |
| 6100 | Debug | `TrapperFrameReceived` | The trapper took a frame's values. | Nothing. |
| 6101 | Warning | `TrapperFrameRejected` | The trapper couldn't read a frame as values from a sender. | Check what the peer sends. |
| 6102 | Error | `TrapperWriteFaulted` | The trapper's writer threw on some values of a frame. They were answered as failed. | **Alert.** Check the store behind the trapper. |
| 6103 | Warning | `TrapperAgentIdBehind` | An agent sent a value id lower than the last one it delivered in the same session. | Check the network, and whether two agents use one host name. |
| 6104 | Warning | `TrapperValuesNotStored` | Some values of an agent's frame couldn't be stored. The frame was answered `failed`, so the agent sends it again. | **Alert.** Check the store behind the trapper, and its limits. |
| 6200 | Debug | `PassiveCheckAnswered` | A passive check was answered: with a value, with no value, or as not supported. | Nothing. |
| 6300 | Debug | `ConnectorReceived` | A connector endpoint took a body of records. | Nothing. |
| 6301 | Warning | `ConnectorLineRejected` | A connector's body wasn't readable. None of it was taken, and the server was answered 400. | Check that the connector on the server sends item values or events as the endpoint expects. |
| 6302 | Warning | `ConnectorSinkClosed` | The endpoint's reader closed while a body was being taken. The server was answered 503 and sends the whole body again. | Expect repeated records after a restart. |
| 6303 | Warning | `ConnectorRefused` | The endpoint refused a request: a missing or wrong token, or a peer that isn't allowed. The server was answered 401 or 403. | Give the connector object the endpoint's token, or add the peer to `AllowedPeers`. |
| 6304 | Warning | `ConnectorHandlerFailed` | The endpoint's handler threw while it took a body. The server was answered 503 and sends the whole body again. | Correct what the handler throws. |
| 7000 | Information | `ProxyConfigReceived` | The proxy holds a configuration from the server, whole or merged from a change. | Nothing. |
| 7001 | Warning | `ProxyConfigPullFailed` | The proxy couldn't pull its configuration. It keeps the one it holds. | **Alert.** Check the server's address, port, and encryption. |
| 7002 | Warning | `ProxyConfigRefused` | The server refused to give the proxy its configuration. `Status.LastRefusal` has the reason. | **Alert.** Check the proxy's name and its mode on the server, and its version. |
| 7003 | Information | `ProxyVersionAdopted` | The proxy announces the server's version from here on, because a server configures only proxies of its own major and minor version. | Nothing. |
| 7010 | Debug | `ProxyDataSent` | A page of history went to the server, and the server answered. | Nothing. |
| 7011 | Warning | `ProxyUploadRefused` | The server refused a page. It's kept and sent again. | Read the reason. Values older than `OfflineBuffer` are dropped while it lasts. |
| 7012 | Warning | `ProxyUploadHeld` | The server disabled uploads of history. The proxy holds its history and asks until they're enabled. It's logged once for each pause. | **Alert.** Check on the server why it paused them. The store fills meanwhile, and values older than `OfflineBuffer` are dropped. |
| 7013 | Information | `ProxyUploadResumed` | The server enabled uploads again. | Nothing. |
| 7014 | Warning | `ProxyValuesUnmapped` | Stored values were dropped, because their item left the configuration before they were sent. | Nothing, if the items were removed on purpose. |
| 7015 | Warning | `ProxyTasksIgnored` | The server sent tasks, such as remote commands, and the proxy has no handler for them. | Give the proxy a task handler with `OnTask`, if you want them to run. |
| 7016 | Warning | `ProxyUploadFailed` | A page couldn't be exchanged with the server. It keeps its ids and is sent again. | Check the connection to the server if it repeats. |
| 7017 | Warning | `ProxyProviderFailed` | A data provider threw. Its page is skipped this turn, and it's asked again at the next. | Correct what the provider throws. |
| 7018 | Warning | `ProxyTaskHandlerFailed` | The task handler threw. The failure of a remote command is reported to the server as its result. | Correct what the handler throws. |
| 7019 | Warning | `ProxyTaskResultDropped` | The store for task results is full or closed, so a result wasn't kept. The server never learns that the task ran. | **Alert.** Raise `MaxItems`, and check the connection to the server. |
| 7020 | Warning | `ProxyValueRefused` | A value was refused by Zabbix's own rules: the item's type, its allowed hosts, or a disabled item. It's logged once an hour for each host, key, and reason, and `zabbix.proxy.values` counts every one. | Correct the item, or stop sending to it. |
| 7021 | Warning | `ProxyTaskExpired` | A remote command arrived after its time to live. It wasn't run, and its result says that it expired. | Run it again from the server. Check whether an earlier command blocks the queue. |
| 7022 | Warning | `ProxyTasksDroppedAtStop` | The server sent tasks while the proxy stopped. They weren't run. | Run them again from the server. |
| 7023 | Warning | `ProxyValuesAbandoned` | The proxy stopped with values the server never took, in a store in memory. They're lost. | **Alert.** Use a durable store, or raise `DrainTimeout`. |
| 7024 | Warning | `ProxyTasksDroppedAtCapacity` | Server tasks exceeded the runner's task-count or estimated-memory limit. Remote commands were reported failed; other task kinds weren't run. | **Alert.** Check for a blocked task handler and an unexpected task rate. |
| 7030 | Error | `ProxyLoopFaulted` | One of the proxy's loops met a failure it doesn't expect, and stopped. Stopping the proxy throws it. | **Alert.** Restart the proxy, and report the exception. |
| 7031 | Warning | `ProxyConversationFailed` | A conversation with a passive proxy's server failed or was refused. What it carried is kept. | Check the connection if it repeats. |
| 7032 | Warning | `ProxyConfigVetoed` | Your configuration callback refused a configuration. The proxy keeps the one it holds. | Nothing, if you meant to refuse it. |
| 7033 | Warning | `ProxyStatsProviderFailed` | Your statistics callback threw. `zabbix.stats` was answered without its data, and the next request asks again. | Correct what the callback throws. |
| 7034 | Warning | `ProxyConfigHandlerFailed` | Your configuration callback threw. The server was answered `failed` and sends the configuration again, and the proxy keeps the one it holds. | Correct what the callback throws. |
| 7035 | Warning | `ProxyServerRequestRefused` | A peer that isn't one of a passive proxy's servers sent one of the server's requests. It was answered `failed`. | Add the address to `Server` if it's your server's. |
| 7036 | Warning | `ProxyNeverConfigured` | A passive proxy's server asks for tasks and never sends a configuration, which is what a proxy of another major and minor version sees. It's logged once. | Set the proxy's `Version` to the server's, unless the server's `ProxyConfigFrequency` is longer than the time in the message. |
| 7040 | Error | `ProxyPageInvalid` | The server refused rows that it couldn't read, while it took the rest. They're dropped, because it would refuse them every time. | **Alert.** Read the reason, and correct what makes the rows. |

## Community.Zabbix.Agent.DotNet

Finding and naming applications (80xx), the sessions with them (81xx), and their instruments (82xx). See
[.NET applications](../sdk/10-dotnet-applications.md#events).

| Id | Level | Name | What it means | What to do |
| --- | --- | --- | --- | --- |
| 8000 | Debug | `DotNetEndpointsScanned` | A scan found the diagnostics ports of .NET processes. | Nothing. |
| 8001 | Warning | `DotNetScanFailed` | The folder of diagnostics ports couldn't be listed. `dotnet.app.discovery` isn't supported until it can. It's logged at the 1st, 10th, 100th, … failure. | Give the agent's account access to the folder: [Give the agent access](../sdk/10-dotnet-applications.md#give-the-agent-access). |
| 8002 | Debug | `DotNetProcessSkipped` | A process was left out: older than .NET 6, not answering yet, not in `Applications`, or answering for another process. | Read the reason if you expected the application. |
| 8003 | Warning | `DotNetProbeFailed` | A process didn't answer on its diagnostics port: a crashed process left the port behind, or the process is too busy. The agent asks again, less often each time. It's logged once for each port. | Nothing if the process is gone. |
| 8004 | Warning | `DotNetServiceNameUnusable` | A process's `OTEL_SERVICE_NAME` can't name an application, so it gets the name in the message. It's logged once for each application. | Change the variable to a name without the characters an item key can't hold. |
| 8005 | Warning | `DotNetApplicationNameTaken` | Another running application has the same name, so this one is named with its process id. It's logged once for each application. | Give each instance its own `OTEL_SERVICE_NAME`. |
| 8006 | Warning | `DotNetApplicationLimitReached` | More applications run than `MaxApplications` allows. This one isn't discovered or read. It's logged once for each application. | Name the ones you want in `Applications`, or raise `MaxApplications`. |
| 8007 | Warning | `DotNetPortHeldByAnother` | A diagnostics port is held by another process than the one it's named for. The agent sends it nothing, and asks again later. It's logged once for each port. | Find out which process holds the port: it may have been planted. |
| 8100 | Information | `DotNetApplicationAttached` | The agent started to read an application. | Nothing. |
| 8101 | Information | `DotNetApplicationDetached` | The agent stopped reading an application: its process ended, no key asked for it for an hour, or the agent stopped. | Nothing. |
| 8102 | Warning | `DotNetSessionFailed` | A session with an application ended or didn't start, though its process still answers. The agent reconnects. It's logged at the 1st, 10th, 100th, … failure. | **Alert.** Check the application if it repeats. |
| 8103 | Warning | `DotNetMetricsSessionShared` | Another tool already reads the application's meters, with its own interval and limits. The agent reads them at that pace. It's logged once for each session. | Stop the other tool, or give both the same settings. |
| 8104 | Warning | `DotNetMetricsSessionTaken` | Another tool holds the application's meters, and this version of .NET lets one tool read them. Only the runtime's counters are read. It's logged once for each session. | Stop the other tool. From .NET 8, tools with the same settings share the meters: [Run it beside dotnet-counters or dotnet-monitor](../sdk/10-dotnet-applications.md#run-it-beside-dotnet-counters-or-dotnet-monitor). |
| 8105 | Warning | `DotNetRuntimeLimitReached` | The application's runtime tracks as many series or histograms as the agent asked for, and doesn't report the rest. It's logged once for each session and limit. | Raise the option the message names. It costs the application memory. |
| 8106 | Warning | `DotNetApplicationError` | The application's runtime reported an error while it measured. It's logged at the 1st, 10th, 100th, … error. | Correct the instrument the error names, in the application. |
| 8107 | Debug | `DotNetEventsLost` | The session's buffer in the application overflowed, and events were lost. | Nothing once. If it repeats, the agent doesn't read fast enough: check the load on its host. |
| 8108 | Warning | `DotNetSweepFailed` | The agent's clean-up of idle sessions, which runs each minute, failed. The next one runs a minute later. | Report the exception if it repeats. |
| 8200 | Warning | `DotNetInstrumentKeyInvalid` | An instrument's name, or the values of its tags, can't make an item key. Those series are left out. It's logged once for each instrument. | Change the instrument's name or the tag's values, in the application. |
| 8201 | Warning | `DotNetSeriesLimitReached` | An instrument made as many series as its limit allows. Series with other tag values are dropped. It's logged once for each instrument. | Raise `Meters:MaxSeriesPerInstrument` or the instrument's `MaxSeries` under `DotNetApplications`. |
| 8202 | Warning | `DotNetInstrumentKeyTaken` | Two meters have an instrument whose keys are the same. The second is left out. It's logged once for each instrument. | Rename one of the instruments, in the application. |
| 8203 | Warning | `DotNetMacrosClash` | The tags of an instrument don't make distinct discovery macros. It's left out of `dotnet.metric.discovery`. It's logged once for each instrument. | Rename one of the tags, in the application. |
| 8204 | Warning | `DotNetMeterPrefixUnsupported` | `MeterNames` holds a prefix such as `Orders*`, and the application runs on a .NET before 9, which takes whole names only. It's logged once for each application and meter. | Write the meter's whole name. |
| 8205 | Warning | `DotNetSessionLimitReached` | An application's session reported more series, instruments, or event counters than the agent keeps. The rest are dropped. It's logged once for each session and limit. | Find what in the application makes so many names, or raise `MaxTimeSeries`. |
