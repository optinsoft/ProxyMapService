# ProxyMapService 1.0.17 Release Notes

## Configuration: Secrets and Environment Variables

Secret values (JWT keys, proxy authentication passwords, certificate file passwords, WireGuard private keys) no longer have to be stored in `appsettings.json` in plain text. Any of these values may contain a `"${ENV_VARIABLE}"` placeholder, which is substituted with the environment variable when the configuration is loaded:

```json
"Authentication": {
  "Jwt": {
    "Enabled": true,
    "Key": "${JWT_SECRET_KEY}"
  }
}
```

* Supported in: the JWT secret (`Authentication:Jwt:Key`), proxy authentication (`Authentication.Password`, `ProxyServer.Password` — including per-host rules), SSL certificate file passwords (`Password` of `ServerCertificate` / `CACertificate` sections, global and per-port/per-host overrides) and WireGuard tunnels (`ClientPrivateKey`, `ServerPublicKey`, `PresharedKey`).
* If the variable is not set, the raw `${VARIABLE_NAME}` text is kept unchanged, so a missing configuration remains visible instead of silently turning into an empty value.
* `$${VARIABLE}` is an escape that produces the literal text `${VARIABLE}` without expansion.
* As before, any configuration value can also be overridden with an environment variable using the standard ASP.NET Core naming convention (`:` → `__`, e.g. `Authentication__Jwt__Key=...`).

See the new "Secrets and Environment Variables" section in `README.md`.

## Dashboard: New "Rules" Tab

A new top-level **Rules** tab (right after **Stats**) shows the configuration that the running proxy service actually uses — the rules loaded at the last service start, not the raw `appsettings.json`. The view is read-only: rules are re-read only when the proxy mapping tasks are (re)started.

The tab has three subsections:

* **Port Mappings** — one expandable row per `ProxyMappings` entry: listening port range, bind address, mode, color-coded action badge (Proxy / Bypass / Deny / File), upstream proxy chain, WireGuard tunnel, TLS mode (Decrypt / Passthrough), header rules and authentication summary. The expanded row shows the full `Listen` settings, reverse proxy target, authentication, upstream proxy servers, request/response header rules and SSL/DNS overrides.
* **Host Rules** — the `HostRules` table: order of application, host name or regex pattern, host port, action, WireGuard tunnel, TLS, record split, headers and upstream proxy. A rule with action `Allow` is displayed as *inherit* (it keeps the mapping's action); inherited values are shown dimmed so that explicit overrides are immediately visible. The expanded row shows all override values of the rule.
* **Global Defaults** — cards for the global `HTTP` (including global request/response header rules), `SslClientOptions`, `SslServerOptions`, `DNS`, `Session API` and TLS detection settings.

A status line above the tables shows when the configuration was loaded and the rule counts: `Config loaded at 10:55:40 · 3 mappings · 12 host rules · Read-only (restart to apply)`. The data is fetched when the tab is opened (and after login) and can be reloaded with the **Refresh** button.

**Secrets are masked on the server side**, before anything reaches the browser: a secret written in the configuration as `"${ENV_VARIABLE}"` is displayed as the placeholder itself, every other password/key value is displayed as `***`.

## Internal

* The `"${ENV_VARIABLE}"` expansion is implemented behind an `IValueExpander` interface declared in the configuration layer; the implementation is registered once at the composition root, so the proxy configuration classes no longer depend on the utility namespace. The default (not-yet-registered) expander is a safe no-op.
