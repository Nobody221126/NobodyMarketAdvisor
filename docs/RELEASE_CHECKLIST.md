# Release checklist

## Build verification

The build requires the .NET 8 SDK and a local Windows x64 copy of Nobody - The Turnaround with BepInEx 6 IL2CPP interop already generated.

The direct steps below produce the compiled plugin from the release tag.

```powershell
git clone https://github.com/Nobody221126/NobodyMarketAdvisor.git
Set-Location NobodyMarketAdvisor
git checkout v0.4.3

$game = 'C:\Games\Nobody'
dotnet run --project tests/DailyRecommendations.Tests/DailyRecommendations.Tests.csproj -c Release
dotnet build src/NobodyMarketAdvisor/NobodyMarketAdvisor.csproj -c Release "-p:GameDir=$game"
.\package.ps1 -GameDir $game
```

The DLL is `src/NobodyMarketAdvisor/bin/Release/net6.0/NobodyMarketAdvisor.dll`. The ZIP should contain that DLL under `BepInEx/plugins/`, plus the README, changelog, license, and third-party notices.

## Before publication

- Check that the release tag builds and that the test suite passes.
- Check the ZIP manifest and install or load the version it contains on an isolated game copy.
- Verify that the public source tag and build instructions are accessible when the Nexus page goes live.
- Use [NEXUS_DESCRIPTION.md](NEXUS_DESCRIPTION.md) and screenshots captured in the game.
- Add BepInEx 6 IL2CPP for Windows x64 as an off-site requirement. Mark the ZIP as the main file and list the tested game and BepInEx builds.
- Select **AI-Generated Content** for the code and icon, and **AI Media** for the page text. Follow the current [Nexus AI disclosure and permissions guidance](https://help.nexusmods.com/article/180-ai-policy-changes-2026).

If Nexus requests a source review, provide the actual mod page URL, the file being reviewed, the source tag, and the commands under [Build verification](#build-verification). See [Nexus quarantine guidance](https://help.nexusmods.com/article/117-why-has-my-mod-been-quarantined).
