# Azure SignalR – Wrong JWT on Reconnect Repro

## Prerequisites

- .NET 10 SDK
- An Azure SignalR Service instance (Free tier is fine)

## Setup

```bash
dotnet user-secrets init
dotnet user-secrets set "Azure:SignalR:ConnectionString" "Endpoint=https://<name>.service.signalr.net;AccessKey=<key>;Version=1.0;"
dotnet run
```

Open the URL shown in the console, click **Connect**, then use DevTools to go offline for ~30-60s and back online. Observe that reconnections now fail with 401 because SignalR is sending Azure's JWT to the application server.
