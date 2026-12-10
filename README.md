# Keryx Control 0.9.0 · PMN Edition

Keryx Control is a community-built Windows x64 console for solo and pool mining on NVIDIA GPUs. The PMN theme uses the [Parmeton Network](https://parmeton-network.com/) palette and brings together hashrate history, GPU telemetry, power controls, and activity logs. The interface supports English and French.

## Getting started

1. Extract the portable Windows package into a writable folder.
2. Extract [Keryx Miner 0.6.4-PoM for Windows](https://github.com/Keryx-Labs/keryx-miner/releases/tag/v0.6.4-PoM) into `miner`, including its DLLs. This miner requires NVIDIA driver 595 or later.
3. For solo mining, place the [Keryx Node 1.6.9-PoM](https://github.com/Keryx-Labs/keryx-node/releases/tag/v1.6.9-PoM) Windows binaries in `keryxd`, then start and sync the node. For pool mining, enter a Keryx Stratum v3 URL. The optional [Suprnova 0.18.4](https://github.com/ocminer/keryx-miner-supr/releases/tag/v0.18.4) Windows NVIDIA package goes in `miner-suprnova` or can be selected with **Browse**.
4. Open `KeryxControl.exe`, enter your `keryx:` address, and select your GPUs. In solo mode, use **Authorization** if the miner requests an escrow certificate.

The portable package includes the .NET runtime. Download the miner and node separately using the links above. The first mining run may download a PoM model. Existing preferences are stored in `%LOCALAPPDATA%\KeryxControl\settings.json`.

## Build and test

Run these commands from the repository root with the .NET SDK on Windows.

```powershell
dotnet build src/KeryxControl.csproj -c Release
dotnet run --project src/Tests/KeryxControl.SmokeTests.csproj -c Release
dotnet publish src/KeryxControl.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o artifacts/KeryxControl-PMN-win-x64
```
