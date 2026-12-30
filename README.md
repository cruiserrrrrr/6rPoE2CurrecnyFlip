# 6rFlip

**Beta:** the app is still in development. Features are not yet complete, and bugs may occur.

**English** · [Русский](README.ru.md)

Item price checks and currency exchange routes for **Path of Exile 2**, in an overlay above the game.

<a href="https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip/releases"><img src="docs/images/download-en.svg" width="336" height="72" alt="Download for Windows" /></a>

[![Total app downloads](https://raw.githubusercontent.com/cruiserrrrrr/6rPoE2CurrecnyFlip/download-stats/downloads.svg)](https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip/releases)

[Website](https://cruiserrrrrr.github.io/6rPoE2CurrecnyFlip/) · [Guide](docs/QUICKSTART.md) · [Changelog](CHANGELOG.md)

## Item prices — Ctrl+D

Hover over an item and press **Ctrl+D** to see a price estimate and listings from the official trade site.

- Click to toggle modifiers, pseudo stats, base type and rarity.
- Adjust values in the panel on the right. Only the minimum is set by default; the maximum is optional.
- Filter weapons by total, physical and elemental DPS, critical hit chance and attack speed.
- Hover over a listing to inspect the item. Listing prices keep the seller’s currency.
- Choose the estimate currency in global settings: Divine, Chaos or Exalted.

The first search uses a selection of important modifiers. Settings also offer all modifiers or manual selection. Click back into the game to close the price check.

## Currency routes — Alt+V

Open a pair on Currency Exchange, hover over the exchange rate, hold **Alt** and press **V**. Review the captured order book and confirm the pair.

- GGG history loads automatically and suggests which pairs to check next.
- Flips and routes of 2–5 exchanges recalculate after you confirm a capture.
- Each route shows the required amount, potential profit and exchange steps.
- Search covers all added currencies. Budget, gold and other limits are optional.

<p>
  <img src="docs/images/price-check.png" width="375" alt="Item price check: ring modifiers, value sidebar and trade listings" />
  <img src="docs/images/interface.png" width="332" alt="Divine → Mirror → Divine currency route with exchange steps" />
</p>

*Interface examples with demonstration data, not current prices.*

## Get started

1. Download `6rFlip-<version>-win-x64.zip`, extract the entire archive and run `6rFlip.exe`.
2. Set PoE2 to English and use windowed or borderless mode.
3. Select your league in 6rFlip settings. Use **Ctrl+D** for items and **Alt+V** for order books.

Requires **Windows 10/11 x64**. No separate .NET or Python installation is needed. Choose English or Russian in global settings; the app starts in English by default.

For currency captures, open **Review** and click **Confirm pair**. The **Routes** tab updates automatically. The gear button opens settings.

## Updates

In settings, click **Check for updates** and install the available version. You can also download a new archive and choose **Install ZIP**. Your pairs and captures are preserved.

Item estimates reflect asking prices, not completed sales. Currency calculations use prices at capture time; profit from your own orders depends on those orders filling.

[Report a bug](https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip/issues)

If 6rFlip helps you, **[give it a ★ on GitHub](https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip)** to support the project <3
