# Market Advisor

Market Advisor adds a **Market** app to the phone in **Nobody - The Turnaround**. It compares wholesale offers, shows the total after discounts, and lets you place orders for delivery to your warehouse.

## What it does

- Browse clothing and electronics by market or vendor. Use the quantity arrows to see the discounted total and estimated profit for the full order.
- Pay in the app and receive the goods the next time you enter your warehouse with enough room.
- Track orders by purchase day and delivery status. **Clear List** hides delivered orders that match both filters.
- Pin top offers to the gameplay HUD, or turn on the daily reminder. **In stock** shows the units currently in your warehouse.

Estimated profit assumes that every item sells at the suggested sale price shown in Market. Your actual profit depends on the price you charge and other costs.

## Requirements

- Windows x64 and a copy of **Nobody - The Turnaround**. Checkout was tested on game build **10051**.
- [BepInEx 6 IL2CPP for Windows x64](https://builds.bepinex.dev/projects/bepinex_be). The tested build is **6.0.0-be.791**. Launch the game once after installing BepInEx to generate interop assemblies.

Market Advisor can run on its own. With Mobile eShop installed, Market appears after eShop on the phone.

## Installation

1. Close the game and then extract the release ZIP into the game folder.
2. Check that the DLL is at `BepInEx/plugins/NobodyMarketAdvisor.dll`.
3. Launch the game, load a save, open the phone, and select **Market**.

If you use Nobody Mod Manager, import the ZIP through **Add Mod** or use **Update** on the existing Market Advisor entry. Choose one installation method.

## Orders and deliveries

Select a product and a quantity, choose **Review order**, and confirm with **Pay**. Cash is charged when you confirm. Goods arrive on the next warehouse visit with enough room. Orders show the in-game day and time of payment. Older orders display **Time unavailable**. The order list and its cleared entries follow the game save.

Receive pending orders and save your game before removing the mod. Then close the game and remove the DLL through your chosen installation method.

## Build from source

Install the **.NET 8 SDK** and clone this repository. Install the same Windows x64 IL2CPP BepInEx build in your own copy of the game, launch it once to generate `BepInEx/interop`, and then exit the game.

```powershell
$env:NOBODY_GAME_DIR = 'C:\Games\Nobody'
.\build.ps1
.\package.ps1
```

The plugin targets .NET 6. The build script runs the dependency-free .NET 8 tests and builds the DLL into `src/NobodyMarketAdvisor/bin/Release/net6.0`. The package script writes the install ZIP to `dist/`. See [Build verification](docs/RELEASE_CHECKLIST.md#build-verification) for the equivalent direct commands.

## Support

For a bug report, include the game build, BepInEx version, Market Advisor version, and the steps that show the problem. Relevant lines from the BepInEx log are helpful. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Source and credits

Market Advisor uses the [Source-Available License](LICENSE) for personal, non-commercial use. Reuploads and public distribution of modified versions require the author's written permission. See [third-party notices](THIRD_PARTY_NOTICES.md).

**Nobody221126 / StardrownValley** defined the features, provided in-game observations, tested the mod, and reviewed its design. **OpenAI Codex** was used for code, debugging, and documentation. **OpenAI ImageGen** generated the in-game Market shortcut artwork.
