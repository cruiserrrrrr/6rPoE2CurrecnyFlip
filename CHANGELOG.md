# Changelog

**English** · [Русский](CHANGELOG.ru.md)

## 0.1.24

- Change item price-check and order-book capture shortcuts in Settings → Hotkeys. New keys apply immediately and are saved between launches.
- Conflicting shortcuts keep the previous binding. Restore defaults or cancel recording with Esc.
- Hints follow your shortcuts; custom Shift combinations preserve item copying.

## 0.1.23

- Price-check modifiers, sidebar minimums and pseudo-stats now include the magnitude shown in advanced item text, including catalyst quality.
- Recognizes typed quality on jewellery and preserves fractured crafted modifiers. Already-final trade values and unscalable stats keep their original values.

## 0.1.22

- Small item-price estimates and ranges now round to three significant digits instead of displaying long decimals. Full values remain available on hover.

## 0.1.21

- English and Russian interfaces, with a language selector in global settings.
- Language changes apply immediately and preserve open items, filter values, saved pairs and route selections.
- Settings, help, trade results and app error messages follow the selected language. Game item and currency names remain in English.

## 0.1.20

- Redesigned overlays with compact headers, lighter buttons, Inter, and a separate global settings window.
- The currency panel collapses to 124×34; opening settings preserves price-check filters.
- Rare items show their base type instead of a random name. Fractured modifiers appear in gold and become ordinary modifiers after being disabled.
- Choose an estimate currency, use K/M amount formatting, and optionally show names beside currency icons.

## 0.1.19

- Important modifiers are selected for the initial search, with All and Manual alternatives.
- Weapon filters for total, physical and elemental DPS, critical hit chance and attack speed.
- Numeric price-check filters set only a minimum by default. Maximums are entered manually.
- Quick search modes change only the minimum and preserve a manually entered maximum.

## 0.1.18

- Compact price check: click the name, rarity, properties and modifiers to toggle filters; edit values in the sidebar.
- Local and global properties are resolved from the item type; variant selectors were removed.
- Listings use currency icons and show an item preview on hover.
- Clicking the game closes the price check. Instant buyout is the default; availability is a global setting.

## 0.1.17

- Ctrl+D copies the item immediately, without waiting for Ctrl release. Fixed false “another window changed the clipboard” errors.
- The overlay hides with the game and when switching apps. It stays out of the taskbar and Alt+Tab; controls are available in the tray.
- League moved to global settings and search modes to the bottom. Removed the price-currency selector: listings use each seller’s currency.

## 0.1.16

- Ctrl+D item price checks with individual modifier and pseudo-stat toggles.
- Minimum/maximum fields moved into a sidebar outside the item card.
- Searches update when filters change; estimates show the median of the selected lower-price sample.

## 0.1.15

- GGG history loads at startup and checks for updates every 30 minutes.
- The Scan tab suggests pairs and shows which captures are needed to check a route.
- Routes recalculate after captures, imports and filter changes.
- In-game icons beside currency names, including gem levels.

## 0.1.14

- Duplicate cycles are grouped; starting currency and execution variants are selected within route steps.
- Trade-size selection accounts for flips that become profitable after rounding a larger trade.
- Source code published under MIT.

## 0.1.13

- Removed the README, changelog and guide from the Windows ZIP.

## 0.1.12

- In-app updates without signing in to GitHub.
- Removed the token field and unnecessary settings explanations.
- Shortened the README and guide.

## 0.1.11

- Search across all added currencies. Budget, gold, profit and freshness became optional limits.
- Fixed Mirror flip calculations and large-value filter errors.
- Added in-app updates and ZIP installation with data preservation.
- Removed the 20-capture storage limit.
- New palette, consistent corner radii and smooth tab transitions.

## 0.1.10

- Compact overlay with Pairs, Review and Routes tabs.
- Scan status appears over the game.
- Draggable, resizable and collapsible panel.
- Better recognition of gem names and merged order-book rows.

## 0.1.9

- Improved currency and number recognition.
- Support for one-sided order books, two-line names and gem levels.
- Changed the capture shortcut to **Alt+V**.

## 0.1.8

- Fixed missing decimal points and extra digits.
- Improved recognition of aggregate rows with `<` and `>` signs.

## 0.1.7

- Fixed skipped visible rows and repeated digits in stock amounts.

## 0.1.6

- Partially recognized rows are preserved for correction.
- App version shown in the interface.

## 0.1.5

- Improved recognition of short rates and small numbers.

## 0.1.4

- Improved recognition at different interface scales.
- Fixed detection of split I Have and I Want headers.

## 0.1.3

- Dark theme, fixed action buttons and collapsible filters.
- Recognition errors remain visible while scrolling.

## 0.1.2

- Improved currency-name recognition.
- Names can be corrected manually while preserving recognized rows.

## 0.1.1

- Automatic detection of currencies and the order book in captures.
- Region calibration for nonstandard interface layouts.

## 0.1.0

- Flips, triangles and routes of up to five exchanges.
- Manual pair entry, image imports and recognition review.
- Saved workspaces and GGG history loading.
