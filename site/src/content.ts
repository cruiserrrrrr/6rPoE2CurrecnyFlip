export type Language = 'en' | 'ru'

type Feature = { title: string; description: string }
type ProductSection = {
  label: string
  heading: readonly [string, string]
  description: string
  features: readonly Feature[]
  imageAlt: string
  caption: string
}

export type Content = {
  meta: { title: string; description: string }
  skipLink: string
  navigation: { label: string; home: string; price: string; exchange: string; start: string; language: string }
  hero: {
    beta: string
    notice: string
    headline: { accessible: string; verb: string; phrases: readonly string[]; ending: string }
    description: readonly [string, string]
    download: string
    explore: string
  }
  price: ProductSection
  exchange: ProductSection
  start: {
    label: string
    heading: readonly [string, string]
    download: string
    install: string
    priceTitle: string
    priceDescription: string
    exchangeTitle: string
    exchangeDescription: string
    requirements: readonly string[]
  }
  support: { label: string; title: string; description: string; action: string }
  footer: { report: string }
}

export const content: Record<Language, Content> = {
  en: {
    meta: {
      title: '6rFlip — item price check and currency exchange for PoE2',
      description: 'Check item prices and find currency exchange routes in Path of Exile 2. Item filters, trade listings and currency flips in an in-game overlay. Download for Windows.',
    },
    skipLink: 'Skip to the app',
    navigation: { label: 'Main navigation', home: '6rFlip — back to top', price: 'Price check', exchange: 'Exchange', start: 'Get started', language: 'Site language' },
    hero: {
      beta: 'Beta',
      notice: 'Still in development. Features are incomplete and bugs may occur.',
      headline: {
        accessible: 'Check item prices, currency flips and trade routes right in PoE2',
        verb: 'Check',
        phrases: ['item prices', 'currency flips', 'trade routes'],
        ending: 'right in PoE2',
      },
      description: ['Item price checks and currency routes.', 'All in an overlay above your game.'],
      download: 'Download for Windows',
      explore: 'Explore the app',
    },
    price: {
      label: 'Item price check',
      heading: ['Your drop in view.', 'Its price, right beside it.'],
      description: 'Hover over an item and press the hotkey. Compare similar trade listings without leaving the game.',
      features: [
        { title: 'The properties that matter', description: 'Toggle modifiers and pseudo stats, then adjust values in the side panel. Weapons include total, physical and elemental DPS, critical chance and attack speed.' },
        { title: 'An estimate with the listings', description: 'Choose your estimate currency in settings. Listings keep the seller’s currency; hover over the eye icon to inspect an item.' },
        { title: 'A starting point for your search', description: '6rFlip selects the item’s main properties. You can change the filters before searching.' },
      ],
      imageAlt: 'Sapphire Ring price check: modifiers and pseudo stats, value fields on the right, estimate and trade listings below',
      caption: '6rFlip interface · example listings',
    },
    exchange: {
      label: 'Currency exchange',
      heading: ['Know what to buy.', 'And what to sell it for.'],
      description: 'Flips and cycles of 2–5 exchanges across your added currency pairs. See the starting amount, profit and each step of the route.',
      features: [
        { title: 'A place to start', description: 'GGG history updates automatically and helps you choose which pairs to check in game.' },
        { title: 'New scan, updated routes', description: 'Confirm an order book to recalculate routes. Execution variants of the same route stay grouped together.' },
        { title: 'All your added currencies', description: 'Budget, gold and starting currency only limit the search when you enable those filters.' },
      ],
      imageAlt: 'Divine Orb → Mirror of Kalandra → Divine Orb route: start with 2962 Divine, receive 2988, with a step-by-step exchange plan',
      caption: 'Example calculation · profit assumes all orders fill',
    },
    start: {
      label: 'Get started',
      heading: ['One app.', 'Two hotkeys.'],
      download: 'Download the ZIP',
      install: ', extract the whole archive and open ',
      priceTitle: 'Check an item',
      priceDescription: 'Hover over an item in game and press the hotkey. Choose properties, adjust values and compare listings.',
      exchangeTitle: 'Find a route',
      exchangeDescription: 'Choose a suggested pair, open it on Currency Exchange and hover over the exchange ratio. Hold Alt and press V. Confirm the scan and check the next pairs — routes update automatically.',
      requirements: ['App UI: EN / RU · game UI: English', 'Windowed or borderless mode'],
    },
    support: { label: 'Support the project', title: 'Enjoying 6rFlip?', description: 'Support the project with a star on GitHub <3', action: 'Star on GitHub' },
    footer: { report: 'Report a bug' },
  },
  ru: {
    meta: {
      title: '6rFlip — прайсчек и обмен валют в PoE2',
      description: '6rFlip — прайсчек предметов и поиск валютных связок в Path of Exile 2. Моды, лоты трейда и маршруты обмена в оверлее поверх игры. Скачать для Windows.',
    },
    skipLink: 'К приложению',
    navigation: { label: 'Главная навигация', home: '6rFlip — в начало', price: 'Прайсчек', exchange: 'Обмен', start: 'Как начать', language: 'Язык сайта' },
    hero: {
      beta: 'Бета',
      notice: 'Функциональность дорабатывается, возможны ошибки',
      headline: {
        accessible: 'Проверяй цену предметов, флипы валют и цепочки обмена прямо в PoE2',
        verb: 'Проверяй',
        phrases: ['цену предметов', 'флипы валют', 'цепочки обмена'],
        ending: 'прямо в PoE2',
      },
      description: ['Прайсчек предметов и валютные связки.', 'Всё в оверлее поверх игры.'],
      download: 'Скачать для Windows',
      explore: 'Посмотреть приложение',
    },
    price: {
      label: 'Прайсчек предметов',
      heading: ['Дроп перед глазами.', 'Цена — рядом.'],
      description: 'Наведи курсор на предмет и нажми хоткей. Сравни похожие лоты на трейде, оставаясь в игре.',
      features: [
        { title: 'Те свойства, которые важны', description: 'Включай моды и псевдосуммы, уточняй значения в боковой панели. Для оружия — общий, физический и элементальный DPS, крит и скорость атаки.' },
        { title: 'Цена вместе с объявлениями', description: 'Валюту оценки выбирай в настройках. Лоты остаются в валюте продавца; предмет можно посмотреть по наведению на глазик.' },
        { title: 'Первый поиск уже настроен', description: '6rFlip выбирает основные свойства предмета. Состав фильтров можно изменить перед поиском.' },
      ],
      imageAlt: 'Прайсчек Sapphire Ring: моды и псевдосуммы, поля значений справа, оценка и таблица лотов снизу',
      caption: 'Интерфейс 6rFlip · демонстрационные лоты',
    },
    exchange: {
      label: 'Обмен валют',
      heading: ['Видно, что купить.', 'И за что продать.'],
      description: 'Флипы и циклы из 2–5 обменов по добавленным валютным парам. С суммой входа, прибылью и шагами каждой связки.',
      features: [
        { title: 'Подсказки, с чего начать', description: 'История GGG обновляется автоматически и помогает выбрать пары для проверки в игре.' },
        { title: 'Новый снимок — новый расчёт', description: 'Подтверди стакан, и маршруты пересчитаются. Варианты исполнения одной связки собраны вместе.' },
        { title: 'Все добавленные валюты', description: 'Бюджет, золото и исходная валюта ограничивают поиск только тогда, когда ты включишь эти фильтры.' },
      ],
      imageAlt: 'Маршрут Divine Orb → Mirror of Kalandra → Divine Orb: вход 2962 Divine, результат 2988 и пошаговый план обмена',
      caption: 'Пример расчёта · прибыль при исполнении всех заявок',
    },
    start: {
      label: 'Первый запуск',
      heading: ['Один запуск.', 'Два хоткея.'],
      download: 'Скачай ZIP',
      install: ', распакуй весь архив и открой ',
      priceTitle: 'Оценить предмет',
      priceDescription: 'Наведи курсор на предмет в игре и нажми хоткей. Выбери нужные свойства, уточни значения и сравни объявления.',
      exchangeTitle: 'Найти связку',
      exchangeDescription: 'Выбери пару из подсказок, открой её на Currency Exchange и наведи курсор на курс обмена. Зажми Alt и нажми V. Подтверди снимок и проверь следующие пары — маршруты пересчитаются сами.',
      requirements: ['Приложение: EN / RU · интерфейс игры: английский', 'Оконный режим или окно без рамки', 'В русской раскладке V — физическая клавиша М'],
    },
    support: { label: 'Поддержать проект', title: 'Нравится 6rFlip?', description: 'Поддержи проект звездой на GitHub <3', action: 'Поставить звезду' },
    footer: { report: 'Сообщить об ошибке' },
  },
}
