# asterdale2
Asterdale 2.0 ( WIP ) — a **Visual IVR** on Asterisk.

One IVR flow (`flows/*.json`) is served two ways at once:
- as a **voice menu** on the phone (Asterisk plays prompts, reads keypad presses), and
- as a **visual menu** in the browser (tap an option instead of listening).

Both drive the same live call. Tapping "Support" on screen moves the call to the support menu, and the phone hears that menu straight away. Pressing a key on the phone updates the screen.

```
 softphone ──SIP/RTP──▶ Asterisk 22 (Docker) ──ARI (REST + WebSocket)──▶ VisualIvr.Server (.NET 10)
                                                                            │  SignalR
                                                         browser (visual menu) ◀─┘
```

## Layout

| Path | What |
|---|---|
| `flows/demo.json` | The demo flow: menus, messages, transfer, hangup. |
| `src/VisualIvr.Core` | Flow model and validator, and the call-session engine. Pure C#, no Asterisk; unit-tested. |
| `src/VisualIvr.Server` | ASP.NET Core: ARI client and event listener, the call orchestrator, the SignalR hub, prompt generation and the web UI (`wwwroot`). |
| `tests/VisualIvr.Core.Tests` | xUnit tests for the flow validator and the engine. |
| `docker/asterisk` | Asterisk 22 LTS image (built from source), plus `pjsip`/`extensions`/`ari`/`http`/`rtp` config. |

## Prerequisites (macOS)

- **Colima** (free, no account) with the Docker CLI:
  ```sh
  brew install colima docker docker-compose
  # let the docker CLI find the compose plugin
  mkdir -p ~/.docker && echo '{ "cliPluginsExtraDirs": ["/opt/homebrew/lib/docker/cli-plugins"] }' > ~/.docker/config.json
  colima start --cpu 4 --memory 4 --port-forwarder grpc
  ```
  `--port-forwarder grpc` matters: Colima's default (`ssh`) forwards TCP only, which breaks SIP and RTP over UDP.
  The setting is saved in `~/.colima/default/colima.yaml`, so after this a plain `colima start` is enough. Run it after each reboot.
- **.NET 10 SDK**: `brew install --cask dotnet-sdk`, or without sudo, Microsoft's `dotnet-install.sh --channel 10.0`.
- **A softphone**: Linphone (`brew install --cask linphone`), Zoiper, or one on your mobile phone.

## Run it

```sh
# 1. Asterisk (the first build compiles Asterisk: ~5–10 min)
docker compose up -d --build
docker compose logs -f asterisk        # wait for "Asterisk Ready."

# 2. The Visual IVR server (also generates the voice prompts with macOS `say`)
dotnet run --project src/VisualIvr.Server
#    -> http://localhost:5080, and the log shows "Connected to ARI"

# 3. Tests
dotnet test
```

### Softphone accounts

| Extension | Username / password | Role |
|---|---|---|
| 1001 | `1001` / `dev1001` | the customer |
| 1002 | `1002` / `dev1002` | the agent (transfer target) |

Server/domain: `127.0.0.1` (port 5060, UDP). In Linphone choose "Use a SIP account" and set transport to UDP.

### Try it

1. Register 1001 (and 1002, if you want to test transfers; Linphone can hold several accounts).
2. Optional: dial **600** (echo test) to check that audio works both ways.
3. Dial **700**. You'll hear a welcome message and a 4-digit code.
4. Open http://localhost:5080 and enter the code. The main menu appears.
5. Tap **Support**: the phone switches to the support menu. Press **1** on the phone: the screen shows the billing message and returns to Support.
6. Choose **Sales**. 1002 rings; answer it and the customer and agent are connected. If 1002 doesn't answer within 30 s, the caller hears "nobody is available" and goes back to the main menu.

Useful while developing:
- `docker compose exec asterisk asterisk -rvvv`: Asterisk console (`pjsip show endpoints`, `ari show apps`)
- `http://localhost:5080/api/sessions`: live sessions (Development only; it shows access codes)
- `http://localhost:5080/?code=1234`: joins directly. A future SMS link will use this.

### Using a phone on your Wi-Fi

Docker forwards the SIP and RTP ports, but Asterisk has to tell the phone where to send audio. Create `.env`:

```sh
EXTERNAL_IP=192.168.1.23   # your Mac's LAN IP: ipconfig getifaddr en0
```

Then run `docker compose up -d`, register the phone against that IP, and start the server with `dotnet run --project src/VisualIvr.Server --urls http://0.0.0.0:5080` so the phone's browser can reach it.

> Not yet tested with Colima. Colima publishes container ports on `127.0.0.1` by default, so a phone on the LAN may not reach 5060/RTP until Colima is configured to forward on all interfaces.

## How it works

- `extensions.conf` sends 700 to `Stasis(visual-ivr)`, which hands the call to the .NET server over ARI.
- `IvrEngine` (Core) is a small state machine. Keypad presses and screen taps both go through `HandleInput`, which returns one `PlayCommand`: media to play, then optionally *transfer* or *hang up*.
- `CallOrchestrator` handles ARI events (`StasisStart`, `ChannelDtmfReceived`, `PlaybackFinished`, `StasisEnd`) and hub calls one at a time behind a single gate. It stops the current prompt and plays the new one (barge-in), dials and bridges the agent, and pushes `sessionUpdated` to the browser.
- Prompts are generated from the flow text into `docker/asterisk/sounds/visualivr/<flow>/<node>.sln` (8 kHz signed linear). That folder is mounted into Asterisk. Only changed prompts are regenerated.

## Dev-only shortcuts (fix before production)

- The credentials in `ari.conf`, `pjsip.conf` and `appsettings.json` are placeholders.
- Access codes are 4 digits and guessable. For real use, link the screen with a signed one-time token, sent by SMS or shown in an app.
- Sessions are in memory, so a server restart drops them, and one global gate serialises all calls (fine for development).
- TTS uses macOS `say`. Use recorded prompts or a TTS service for production.
- The SignalR client loads from a CDN.

## Roadmap

1. **Thin slice** (this): one flow as voice and visual, live sync, transfer to an agent.
2. **Entry points**: an SMS link during the call (provider TBD); web-first entry that starts on the page and then calls or requests a callback; no-input timeouts and retries.
3. **Contact centre**: queues and agents, callback scheduling, call data passed to the agent.
4. **Flow designer**: a visual editor that saves the same flow JSON, with versioning, validation and publishing to the running server.
