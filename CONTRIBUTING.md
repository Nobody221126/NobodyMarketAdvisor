# Contributing

Open an issue for a reproducible bug or a feature idea. Include the Market Advisor version, game build, BepInEx version, enabled mods, and steps to reproduce. Share relevant log lines with private paths and details removed. A small screenshot of the affected screen is useful.

Run the dependency-free tests before submitting changes.

```powershell
dotnet run --project tests/DailyRecommendations.Tests/DailyRecommendations.Tests.csproj -c Release
```

Check phone and warehouse changes on an isolated game copy. Keep test saves, generated interop, and local notes in your working environment. See [LICENSE](LICENSE) for permissions concerning modified releases and redistribution.
