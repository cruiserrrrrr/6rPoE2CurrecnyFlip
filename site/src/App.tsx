import { ArrowDown, ArrowUpRight, Download, Star } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Silk } from '@/components/Silk'
import { Cursor } from '@/components/Cursor'
import { Navigation } from '@/components/Navigation'
import { AnimatedHeadline } from '@/components/AnimatedHeadline'
import './App.css'

const repository = 'https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip'
const releases = `${repository}/releases`

function App() {
  return (
    <>
      <a className="skip-link" href="#app">К приложению</a>
      <Cursor />
      <Navigation repository={repository} />
      <main>
        <section className="hero" id="top" aria-labelledby="hero-title">
          <Silk />
          <div className="hero-content">
            <p className="beta-notice"><span>Бета</span> Функциональность дорабатывается, возможны ошибки</p>
            <AnimatedHeadline />
            <p className="hero-description">Прайсчек предметов и валютные связки.<br />Всё в оверлее поверх игры.</p>
            <Button asChild size="lg" className="download-button">
              <a href={releases}><Download data-icon="inline-start" aria-hidden="true" /> Скачать для Windows</a>
            </Button>
            <p className="platform">Windows 10 / 11 · x64</p>
          </div>
          <a className="scroll-link" href="#app">Посмотреть приложение <ArrowDown aria-hidden="true" /></a>
        </section>

        <section className="product product-price section-width" id="app" aria-labelledby="price-title">
          <div className="product-copy">
            <p className="eyebrow">Прайсчек предметов <span className="shortcut"><kbd>Ctrl</kbd><span>+</span><kbd>D</kbd></span></p>
            <h2 id="price-title">Дроп перед глазами.<br /><span>Цена — рядом.</span></h2>
            <p className="section-description">Наведи курсор на предмет и нажми хоткей. Сравни похожие лоты на трейде, оставаясь в игре.</p>
            <dl className="features">
              <div><dt>Те свойства, которые важны</dt><dd>Включай моды и псевдосуммы, уточняй значения в боковой панели. Для оружия — общий, физический и элементальный DPS, крит и скорость атаки.</dd></div>
              <div><dt>Цена вместе с объявлениями</dt><dd>Валюту оценки выбирай в настройках. Лоты остаются в валюте продавца; предмет можно посмотреть по наведению на глазик.</dd></div>
              <div><dt>Первый поиск уже настроен</dt><dd>6rFlip выбирает основные свойства предмета. Состав фильтров можно изменить перед поиском.</dd></div>
            </dl>
          </div>
          <figure className="app-preview price-preview">
            <a className="preview-link" href={`${import.meta.env.BASE_URL}images/price-check.png`} target="_blank" rel="noreferrer" aria-label="Открыть изображение прайсчека в полном размере">
              <img src={`${import.meta.env.BASE_URL}images/price-check.png`} alt="Прайсчек Sapphire Ring: моды и псевдосуммы, поля значений справа, оценка и таблица лотов снизу" width="552" height="771" loading="lazy" />
            </a>
            <figcaption>Интерфейс 6rFlip · демонстрационные лоты</figcaption>
          </figure>
        </section>

        <section className="product product-exchange section-width" id="exchange" aria-labelledby="product-title">
          <div className="product-copy">
            <p className="eyebrow">Обмен валют <span className="shortcut"><kbd>Alt</kbd><span>+</span><kbd>V</kbd></span></p>
            <h2 id="product-title">Видно, что купить.<br /><span>И за что продать.</span></h2>
            <p className="section-description">Флипы и циклы из 2–5 обменов по добавленным валютным парам. С суммой входа, прибылью и шагами каждой связки.</p>
            <dl className="features">
              <div><dt>Подсказки, с чего начать</dt><dd>История GGG обновляется автоматически и помогает выбрать пары для проверки в игре.</dd></div>
              <div><dt>Новый снимок — новый расчёт</dt><dd>Подтверди стакан, и маршруты пересчитаются. Варианты исполнения одной связки собраны вместе.</dd></div>
              <div><dt>Все добавленные валюты</dt><dd>Бюджет, золото и исходная валюта ограничивают поиск только тогда, когда ты включишь эти фильтры.</dd></div>
            </dl>
          </div>
          <figure className="app-preview exchange-preview">
            <a className="preview-link" href={`${import.meta.env.BASE_URL}images/currency-routes.png`} target="_blank" rel="noreferrer" aria-label="Открыть изображение маршрутов в полном размере">
              <img src={`${import.meta.env.BASE_URL}images/currency-routes.png`} alt="Маршрут Divine Orb → Mirror of Kalandra → Divine Orb: вход 2962 Divine, результат 2988 и пошаговый план обмена" width="448" height="681" loading="lazy" />
            </a>
            <figcaption>Пример расчёта · прибыль при исполнении всех заявок</figcaption>
          </figure>
        </section>

        <section className="getting-started section-width" id="start" aria-labelledby="start-title">
          <div className="section-heading">
            <p className="eyebrow">Первый запуск</p>
            <h2 id="start-title">Один запуск.<br /><span>Два хоткея.</span></h2>
            <p className="setup-line"><a href={releases}>Скачай ZIP</a>, распакуй весь архив и открой <span className="filename">6rFlip.exe</span>.</p>
          </div>
          <div className="workflows">
            <article>
              <div className="workflow-heading"><h3>Оценить предмет</h3><span className="shortcut"><kbd>Ctrl</kbd><span>+</span><kbd>D</kbd></span></div>
              <p>Наведи курсор на предмет в игре и нажми хоткей. Выбери нужные свойства, уточни значения и сравни объявления.</p>
            </article>
            <article>
              <div className="workflow-heading"><h3>Найти связку</h3><span className="shortcut"><kbd>Alt</kbd><span>+</span><kbd>V</kbd></span></div>
              <p>Выбери пару из подсказок, открой её на Currency Exchange и наведи курсор на курс обмена. Зажми Alt и нажми V. Подтверди снимок и проверь следующие пары — маршруты пересчитаются сами.</p>
            </article>
          </div>
          <p className="game-requirement">Английский интерфейс игры · оконный режим или окно без рамки<br />В русской раскладке V — физическая клавиша М</p>
        </section>
        <aside className="support section-width" aria-label="Поддержать проект">
          <p>Нравится 6rFlip? <span>Поддержи проект звездой на GitHub &lt;3</span></p>
          <a href={repository}><Star aria-hidden="true" /> Поставить звезду <ArrowUpRight aria-hidden="true" /></a>
        </aside>
      </main>
      <footer className="site-footer section-width">
        <a className="wordmark" href="#top">6rFlip<span className="brand-dot" /></a>
        <div><a href={repository}>GitHub <ArrowUpRight aria-hidden="true" /></a><a href={`${repository}/issues/new`}>Сообщить об ошибке <ArrowUpRight aria-hidden="true" /></a></div>
      </footer>
    </>
  )
}
export default App
