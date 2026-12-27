# Devkit Remote prototype

The companion can display recent sessions, text history, and pending input from a local OpenCode V2 service. It reconnects the browser to the selected session after a disconnect. Respond to pending requests in OpenCode for now.

Build the browser client with a current Node.js LTS and npm, then run the host from the repository root with the .NET 10 ASP.NET Core runtime installed:

```sh
npm --prefix src/Devkit.Remote.Web ci
npm --prefix src/Devkit.Remote.Web run build
opencode service status
dotnet run --project src/Devkit.Remote
```

If `opencode service status` reports `stopped`, run `opencode service start` before launching the companion. The OpenCode password is separate from the Devkit Remote browser sign-in code.

Open `http://localhost:5074` and enter the sign-in code printed by the host. Sign-ins expire after eight hours; signing out closes that browser’s active connection. Restarting the host invalidates all existing sign-ins and generates a new code. Keep the host console private.

Run the companion as the same OS user as your OpenCode V2 service, with `opencode` on `PATH`. At launch it reads the running service's loopback address and password through the OpenCode CLI. Restart the companion if the service address or password changes. The companion does not start, stop, or reconfigure OpenCode.

For a standalone OpenCode instance, set `DEVKIT_REMOTE_OPENCODE_URL` to its loopback origin and provide its password through `DEVKIT_REMOTE_OPENCODE_PASSWORD`. These explicit settings bypass service discovery. `DEVKIT_REMOTE_PORT` changes the companion port, and `DEVKIT_REMOTE_WEB_ROOT` can point to a separately built client directory.

The companion only listens on loopback. For a phone on a private network, put an HTTPS reverse proxy on the same host in front of it. The proxy must preserve the public `Host`, forward WebSocket upgrades, and set `X-Forwarded-Proto` to `https`. The phone uses the same browser sign-in as a local client.
