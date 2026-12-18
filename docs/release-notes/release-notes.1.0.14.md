# ProxyMapService 1.0.14 Release Notes

## WireGuard and AmneziaWG Support

Outgoing traffic can now be routed through a **WireGuard** or **AmneziaWG** tunnel. The protocol stack is implemented entirely in userspace — no WireGuard kernel module or external tools are required:

* **Cryptographic layer**: the Noise IK handshake is performed by the service itself — Curve25519 key agreement and the BLAKE2s hash are provided by [BouncyCastle.Cryptography](https://www.bouncycastle.org/csharp/), while ChaCha20-Poly1305 uses the hardware-accelerated .NET `System.Security.Cryptography` implementation. The response MAC (`mac1`) is verified, cookie replies are sent and accepted when the server is under load, an 8192-packet anti-replay window guards inbound packets, and the session is rekeyed before it expires (default every 2 minutes). ChaCha20-Poly1305 hardware support is required (`PlatformNotSupportedException` otherwise).
* **User-space TCP/IP stack**: every proxied connection becomes a regular TCP connection inside the tunnel — MSS negotiation, window scaling, congestion control, zero-window probing and the RFC 793 persist timer are implemented, along with per-connection receive buffering and diagnostics for unacknowledged data (an `IOException` is raised after the retry limit is exhausted).
* **Configuration**: tunnels are named entries of the new top-level `WireGuardTunnels` section (`Endpoint`, `ClientAddress`, `ClientPrivateKey`, `ServerPublicKey`, optional `PresharedKey`, optional `Dns`, optional `AwgOptions`). A mapping selects its tunnel with `ProxyMapping.WireGuardTunnel`; a `HostRule` can override it per host. The tunnel is created lazily on the first connection and then reused.
* **Standard `.conf` files**: `ConfigFile` points to a WireGuard configuration file (absolute path). `[Interface]`/`[Peer]` keys fill in the settings and take precedence over `appsettings.json`; AmneziaWG parameters in the file enable AmneziaWG automatically; only one `[Peer]` is supported, wg-quick keys like `ListenPort`, `MTU`, `DNS`, `Table` and `PostUp` are ignored (MTU is fixed at 1420 minus the `S4` padding). On Linux a warning is logged when the file is readable by group/others.
* **DNS through the tunnel**: hostnames of connections routed through a tunnel are resolved with raw UDP DNS queries inside the tunnel, so split-horizon names work. The per-tunnel `Dns` section overrides the global DNS settings; the tunnel refuses to start when no DNS server is configured anywhere.
* **AmneziaWG**: the same configuration is used for both protocols — without the extended `AwgOptions` the tunnel speaks plain WireGuard; with them it speaks AmneziaWG. Supported parameters: `Jc`/`Jmin`/`Jmax` (junk packets), `S1`–`S4` (transport padding, MTU reduced accordingly), `H1`–`H4` (obfuscated message types) and `I1`–`I5` (pre-handshake packet templates with `<b 0x..>`, `<r N>`, `<rc N>`, `<rd N>`, `<t>`, `<c>` tags; random fields are regenerated per packet). All parameters are validated at startup (size consistency, distinct handshake message sizes, pairwise distinct `H1`–`H4`).
* **Diagnostics**: `DetailedLogging:LogWireGuard` (off by default) enables detailed WireGuard logging; exception stack traces are no longer included in tunnel error logs.

## Configuration Restructuring

* **Per-mapping overrides moved out of `Listen`**: `RequestHeaders`, `ResponseHeaders`, `SslClientOptions`, `SslServerOptions` and `DnsOptions` are now configured at the top level of a `ProxyMappings` entry instead of inside its `Listen` section. **This is a breaking change** — existing configurations that place these options in `Listen` must be moved up one level. Per-host overrides in `HostRules` are unchanged.
* **`ProxyServer` can be overridden per mapping and per host**: the new `ProxyMapping.ProxyServer` (and `HostRule.ProxyServer`) fields override the proxy server chosen by host rules for the whole mapping (or a single host).
* **`StickyProxyLifetime` moved to `SessionAPI`** (introduced in 1.0.13): the global default is now `SessionAPI.StickyProxyLifetime` (`0` = off); the previous `Listen.StickyProxyLifetime` remains as an optional per-mapping override that takes precedence over the global value. `SessionManager` resolves the effective lifetime as the per-listen override ?? the `SessionAPI` value.
* Type renames in the configuration model (`Listen` → `ListenConfig`, the WireGuard tunnel config → `WireGuardConfig`); the `Listen` key in `appsettings.json` is unchanged.

## Outgoing Connection Architecture

* Outgoing connections are now abstracted behind `IOutgoingConnection` with two implementations: `DirectTcpConnection` (direct connections) and `WireGuardConnection` (tunnel connections), selected by `ConnectionFactory`. A mapping's tunnel setting also applies to the connection to the upstream proxy server, so a tunnel and a proxy can be chained (client → tunnel → proxy → target).
* Direct connections now participate in DNS failure tracking: an IP that failed to connect is penalized for `DnsOptions:FailurePenaltySeconds` and skipped during round-robin selection.
* `CreateOutgoingConnection` only creates the connection object and no longer mutates the session context.

## Session API Fixes

* **WebSocket `url_matched` delivery**: an event matching several subscriptions of a session is now serialized **once** (based on the first matching subscription) and the same buffer is sent to all other matching subscribers, instead of re-serializing the message per subscription.

## Other Changes

* The project now targets **.NET 10.0**.
* New test scripts for HTTP/1.1 and HTTP/2 header editing (`test_httpheaders.ps1`, `test_http2headers.ps1` and related), and the WebSocket API test page (`test-websocket`) was reworked into a full control panel with subscriptions and live traffic logs.
* Unit tests for header editing (`HeadersRule` merge, HTTP/1.1 and HTTP/2 apply, host rewrite policy, HPACK dynamic-table handling) were added to the test suite.
