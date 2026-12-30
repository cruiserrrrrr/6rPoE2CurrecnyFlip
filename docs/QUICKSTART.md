# Using 6rFlip

**Beta:** the app is still in development. Features are not yet complete, and bugs may occur.

**English** · [Русский](QUICKSTART.ru.md)

## Start

Download the Windows ZIP from [Releases](https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip/releases), extract the entire archive into its own folder, and run `6rFlip.exe`. No separate Python or .NET installation is needed.

Set PoE2 to English and use windowed or borderless mode. The current app interface is in Russian; the labels below include their on-screen names.

## Choose what to scan

GGG history loads at startup and checks for new data every 30 minutes. In **Scan («Проверить»)**, choose your league and a suggestion, then select **Check selected route («Проверить выбранную связку»)**. The panel shows I Have and I Want for the next capture.

Suggestions consider market activity, the spread of hourly rates and pairs already checked. A pair that completes a cycle receives extra priority. Historical price variation is not guaranteed profit.

After you confirm a capture, the panel shows the next step. One Alt order book covers both directions; you do not need to swap the currencies for a second capture. Checked pairs leave the queue for 10 minutes. Cached summaries are used offline; data older than six hours does not create new suggestions.

## Add a pair

1. Open a currency pair on Currency Exchange.
2. Hover over the exchange rate and hold **Alt** to reveal the order book.
3. While holding Alt, press **V** — the physical **М** key on a Russian keyboard layout.
4. Wait for the result in **Review («Проверка»)**.
5. Compare the currencies, prices and stock with the capture. Correct fields if needed, then select **Confirm pair («Подтвердить пару»)**.

**Capture («Снимок»)** opens the original image. A `?` marks a field that needs correction.

Use **Recognize PNG («Распознать PNG»)** for a saved image or **Enter pair («Ввести пару»)** for manual input.

## Read routes

Routes recalculate automatically after a confirmed capture, data import or filter change. **Routes («Маршруты»)** shows the starting currency, required amount and profit. Select a route and expand **Selected route steps («Шаги выбранной связки»)** to see the exchanges in order.

By default, the search covers all added currencies and chooses the smallest complete trade for each route. Budget, gold, profit and freshness limits are optional controls in **Filters («Фильтры»)**.

**Own orders («Свои заявки»)** requires placing limit orders and waiting for them to fill. Existing orders use currently available offers. Refresh old captures before trading.

## Check an item’s price

Hover over an item in the game and press **Ctrl+D**. You do not need to release Ctrl first. The app copies the item text once and opens its card over the game.

Click properties, modifiers and pseudo stats to toggle them. The separate right-hand panel edits each row’s minimum and maximum. **Base only («По базе»)** disables modifier filters. **From value («От значения»)** uses the item’s value as the minimum of selected modifiers. **−10%** lowers that minimum by 10% of the item’s value. Maximums are blank by default; manually entered maximums are preserved. Search updates automatically.

The first search selects important modifiers by default. Global settings also offer **All («Все»)** and **Manual («Вручную»)** modes. Weapons show total, physical and elemental DPS, critical hit chance and attack speed as separate filters.

Toggle a unique item’s name, base type and rarity in the header. Rarity can be disabled but cannot be changed to another rarity. Local and global properties are resolved automatically.

The table shows the first 10 inexpensive listings. The estimate uses the median by currency and distinct sellers; with fewer than three sellers, it shows only the minimum. These are asking prices, not confirmed sales. Hover over a listing to inspect the item, or open the search on the official trade site.

League, listing availability and estimate currency are global settings. Conversion uses fresh captures or GGG history for the current league; if a rate is unavailable, the estimate keeps the original currencies and explains why. Instant buyout is selected by default. Every listing shows the seller’s amount and currency icon.

Click the game or press **Esc** to close the price check. The gear opens a separate global settings window. **Alt+V** still captures the currency order book. If another overlay uses Ctrl+D, free that shortcut first.

## Move and resize

- Drag a panel by its header; it becomes translucent while moving.
- Resize from the bottom-right corner.
- **−** collapses or expands the currency panel.
- The gear opens settings.
- **Esc** closes settings or collapses the currency panel.

## Updates and saved data

In settings, select **Check for updates («Проверить обновления»)**, **Download update («Скачать обновление»)**, then **Install and restart («Установить и перезапустить»)**.

You can also download the Windows ZIP from Releases and choose **Install ZIP («Установить ZIP»)**. GitHub’s `Source code` archives are not installation packages.

Pairs and captures are stored in `%LOCALAPPDATA%\6rFlip`. Open this folder from settings. Captures are not deleted automatically; earlier pair saves are kept in `backups`.

## Troubleshooting

| Problem | What to try |
| --- | --- |
| Alt+V does nothing | Focus the game. Free the shortcut if another app uses it. |
| The capture is black | Switch the game to windowed or borderless mode. |
| Currencies or order book not found | Hold Alt over the rate. If needed, use **Calibrate next capture («Калибровка следующего снимка»)** in settings. |
| An item name was not read | Enter its English in-game name in I Have or I Want. |
| Numbers were not read | Open **Capture («Снимок»)** and correct marked fields. Preserve `<` and `>` signs. |
| No routes | Check enabled limits and whether every pair needed for a cycle is present. See **Calculation details («Подробности расчёта»)** for the reason. |
| Updating fails | Download the Windows ZIP from Releases and choose **Install ZIP («Установить ZIP»)**. |

If the issue persists, [open an issue](https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip/issues) with your app version, steps to reproduce and a screenshot of the error.

Panels appear only over active PoE2 and hide when the game is minimized or another app is selected. The tray icon can return to the game, open settings or exit 6rFlip.
