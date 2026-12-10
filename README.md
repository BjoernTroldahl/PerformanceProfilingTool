# PerformanceProfilingTool
A production-grade, stand-alone tool for convenient performance profiling in Unreal Engine. This tool is primarily intended for Windows, but should also support tracing from a dedicated Linux server. This is professional-grade software that needs to be stable, fully-tested, and real-world deployable. No hacks, no shortcuts - solid as a rock.

## Dev Workflow
Performance and testing is of the utmost importance - this tool must be very well-optimized, and there should be as little performance overhead as possible when using this tool to do performance profiling. Use lots of unit tests (any framework, simple is good), and run automated testing.

## Tech Stack
- C# and Avalonia for the stand-alone, front-end, app - UI to control profiling parameters
- C++ for the back-end, Unreal Engine 5.6-integrated, plugin
- Must have support for integration with an established enterprise CI/CD pipeline w. automated performance testing - specifically, it must work with Jenkins and Unreal-native BuildGraph .xml files, Gauntlet C# scripts, Gauntlet C++ Test Controllers and Commandline Tools.

## Basic Architecture & Requirements
The tool must consist of:
- A stand-alone app, built in C# and Avalonia, to handle UI and user settings/configuration of the performance profiling parameters.
- An Unreal Engine plugin, built in C++, acting as a back-end that the stand-alone app communicates with, to handle hooks into both playing-in-editor and playing in a packaged game.

1) The stand-alone app UI must dynamically toggle profiling channels ON/OFF - to provide a complete visual overview of all the Unreal Insights profiling channels you can enable, for user friendliness and ease of use. These should be grouped into clearly marked categories for user friendliness. To ensure scalability, these profiling channels must also be dynamic UI in the front-end tool, that loads based on a .json file with all the possible profiling channels. When you click a button, it must append that profiling channel to a string that once you click the START PROFILING button, it must start profiling with all the selected channels. When you click the STOP PROFILING button, it must then stop. But also, very important, some profiling channels need to be enabled before you launch the packaged game, so the tool needs to support both run-time enabled channels and channels that must be enabled before launching the game - therefore, make sure that channels that are required to be enabled before launching the game are greyed out when not available, similarly, already enabled channels must also be greyed out and not clickable by the user.
The overall UI of the front-end tool should be nuances of darker grey with white text and no drop shadows, and match the style of the Unreal Editor - so that it looks like an Editor Utility Widget.

2) Support for simulated headless client multiplayer. To quickly and easily be able to profile multiplayer-specific performance on a single machine. Tthere must be a way to launch up to 16 headless clients from the same machine, so that network traffic can be profiled with the Network Profiler and/or Networking Insights in quick iiterations.

3) Support for dedicated server profiling - it needs to also be able to support profiling from a dedicated server and tracing to the machine where this tool is active. It only needs to be able to profile the server and one client at max, at the same time.

4) Support for automated performance testing as part of a build pipeline - so that it can integrate with Jenkins, to make builds and server + client build targets for a dedicated server setup.

## Front-End Prototype

The Avalonia front-end currently provides a JSON-driven Unreal Insights channel browser. It supports grouped channels, search, selected-channel trace argument preview, startup-only gating, and preview start/stop controls. The start/stop controls are UI-only until the Unreal plugin is implemented.

The starter catalog is at `PerformanceProfilingTool/Assets/insights-channels.json`. Edit its categories and channel metadata, then use **RELOAD JSON CATALOG** in the app. Each channel has an `id`, `name`, and `description`; optional `requiresLaunch` and `alreadyEnabled` flags control availability and initial state. The starter entries follow the [Unreal Engine Trace channel documentation](https://dev.epicgames.com/documentation/en-us/unreal-engine/trace-in-unreal-engine-5).

Run the app from source with:

```powershell
dotnet run --project PerformanceProfilingTool\PerformanceProfilingTool.csproj
```

Publish a self-contained Windows x64 executable with:

```powershell
dotnet publish PerformanceProfilingTool\PerformanceProfilingTool.csproj -c Release -p:PublishProfile=StandaloneWinX64
```

The publish output contains `PerformanceProfilingTool.exe` and the editable JSON catalog alongside it; the .NET runtime does not need to be installed separately.



## Unreal ProfilingAgent Plugin

`UnrealPlugin/ProfilingAgent` is the back-end the app talks to. Copy the folder into your project's `Plugins/` directory and enable it. It is a runtime module (C++), starts a small HTTP API for every game instance (PIE, packaged clients and dedicated servers), and is compiled out of Shipping builds.

| Command-line argument | Purpose |
|---|---|
| `-ProfilingAgentPort=<port>` | Base port, default `9100`. PIE instance N listens on port + N. |
| `-ProfilingSessionId=<id>` | ID reported by the agent, used to group server and client traces. |
| `-NoProfilingAgent` | Do not start the agent. |

API (protocol version 1; every response has `"ok"`, failures also `"error"`):

| Endpoint | Body |
|---|---|
| `GET /api/v1/status` | Process, role (server/client/...), map and every trace channel with `enabled`/`readOnly`. |
| `POST /api/v1/trace/start` | `{"destination":"host","host":"10.0.0.5","channels":"Cpu,Gpu"}` or `{"destination":"file","fileName":"MyTrace","channels":"Cpu"}` |
| `POST /api/v1/trace/stop` | `{}` |
| `POST /api/v1/trace/channels` | `{"enable":["Counters"],"disable":["Stats"]}` |
| `POST /api/v1/trace/bookmark` | `{"name":"MatchStart"}` |

Quick check without the app:

```powershell
curl.exe http://127.0.0.1:9100/api/v1/status
curl.exe -X POST http://127.0.0.1:9100/api/v1/trace/start -H "Content-Type: application/json" -d "{\"host\":\"127.0.0.1\",\"channels\":\"Cpu,Frame,Bookmark\"}"
curl.exe -X POST http://127.0.0.1:9100/api/v1/trace/stop
```

The listen address comes from the engine's `[HTTPServer.Listeners]` config section (`DefaultBindAddress`, or a per-port `ListenerOverrides` entry). Keep it on `127.0.0.1` for local work and open it to the network only for dedicated servers on the internal network: the API has no authentication.
