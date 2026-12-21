# ProxyMapService 1.0.16 Release Notes

## Connections Monitoring (Dashboard)

A new **Connections** tab shows all connections passing through the proxy in real time:

* **Live updates**: connection lifecycle events (`ConnectionStarted` / `ConnectionUpdate` / `ConnectionEnded`) are pushed to the dashboard over SignalR, so rows appear, update their Sent/Received counters and become Closed/Failed without manual refresh. On (re)connect the full history is loaded from the new `GET /Connections/recent` endpoint.
* **Row state highlighting**: active connections are highlighted green; rejected and failed connections get a distinct background, with the status (`Connected` / `Closed` / `Rejected` / `Failed`) shown in the details pane. Incomplete HTTP transactions are shown grayed out in the HTTP Traffic tab.
* **Fail reasons**: when a connection fails, the reason (from the underlying exception) is reported and displayed in the connection details.
* **Capture control**: connection capture can be paused/resumed (`POST /Connections/toggle`) and the stored history cleared (`POST /Connections/clear`), same as Event Log and HTTP Traffic.
* **Table UX**: hide/show columns (persisted), per-column filters, and two persisted sort options — **Active first** (active connections always on top) and **Newest first** (latest entries on top).

## Dashboard: "Newest first" Sorting

All three list views — **Event Log**, **Connections** and **HTTP Traffic** — now have a **Newest first** checkbox that reverses the display order, so the newest entries appear at the top of the list. The setting is persisted in `localStorage` (per view), like the other viewer options. When enabled, the Event Log auto-scrolls to the top to keep the newest entry in view.

## Dashboard: Fixed Missed Live Updates in Connections

Fixed a Vue reactivity bug where `ConnectionUpdate` events for an existing row did not update the UI: rows are now created as reactive objects. Previously, changes to a row (e.g. a connection ending or Sent/Received counters growing) could remain invisible — and the *Active first* sort was not re-applied — until some unrelated event triggered a re-render.

## HTTP Traffic: Transport Labels

HTTP traffic rows now show the transport used for the request: requests routed through a WireGuard tunnel are prefixed with `[wg:<tunnel>]` (e.g. `[wg:vpn1] http://...`), making it easy to distinguish direct traffic from tunneled traffic.

## DNS: Serve Stale Cache Entries on Failure (stale-if-error)

When the DNS server is unreachable (for example, a WireGuard tunnel is down), the resolver now returns an expired cache entry instead of failing the connection. The entry's lifetime is briefly extended (bounded by `MinCacheTtlSeconds`) to avoid hammering the failing server, and it is revalidated as soon as DNS becomes reachable again.

## WireGuard

* DNS names in the WireGuard endpoint are now resolved with IPv6 lookup disabled (`includeIpv6: false`), avoiding failures on hosts without IPv6 connectivity.

## Packaging

* The single-file bundle is no longer compressed (`CompressionEnabled=false`), which speeds up service startup.
