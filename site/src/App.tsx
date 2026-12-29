import { ArrowDown, ArrowUpRight, Download } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Silk } from '@/components/Silk'
import './App.css'

const repository = 'https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip'
const releases = `${repository}/releases`

function App() {
  return (
    <>
      <a className="skip-link" href="#app">К приложению</a>
      <header className="site-header">
        <nav className="navigation" aria-label="Главная навигация">
          <a className="wordmark" href="#top" aria-label="6rFlip — в начало">6rFlip<span className="brand-dot" /></a>
          <div className="nav-links">
            <a href="#app">Приложение</a>
            <a href="#start">Как начать</a>
            <a href={repository}>GitHub <ArrowUpRight aria-hidden="true" /></a>
          </div>
        </nav>
      </header>
      <main>
        <section className="hero" id="top" aria-labelledby="hero-title">
          <Silk />
          <div className="hero-content">
            <p className="beta-notice"><span>Бета</span> Функциональность дорабатывается, возможны ошибки</p>
            <h1 id="hero-title">Находи флипы<br />и цепочки обмена<br /><span>прямо в PoE2</span></h1>
            <p className="hero-description">Снимай стаканы. Сравнивай связки.<br />Смотри шаги обмена в оверлее поверх игры.</p>
            <Button asChild size="lg" className="download-button">
              <a href={releases}><Download data-icon="inline-start" aria-hidden="true" /> Скачать для Windows</a>
            </Button>
            <p className="platform">Windows 10 / 11 · x64</p>
          </div>
          <a className="scroll-link" href="#app">Посмотреть приложение <ArrowDown aria-hidden="true" /></a>
        </section>

        <section className="product section-width" id="app" aria-labelledby="product-title">
          <div className="product-copy">
            <p className="eyebrow">Из стакана — в связку</p>
            <h2 id="product-title">Видно, что купить.<br /><span>И за что продать.</span></h2>
            <p className="section-description">6rFlip ищет флипы и циклы из 2–5 обменов по добавленным валютным парам.</p>
            <dl className="features">
              <div><dt>Все добавленные валюты</dt><dd>Связки из сохранённых стаканов. Бюджет, золото и исходная валюта — только если нужны.</dd></div>
              <div><dt>Каждый обмен по шагам</dt><dd>Что отдать, сколько получить и какая прибыль получится при исполнении заявок.</dd></div>
              <div><dt>Всё перед глазами</dt><dd>Передвигай оверлей, проверяй снимки и сравнивай маршруты, оставаясь в игре.</dd></div>
            </dl>
          </div>
          <figure className="app-preview">
            <img src={`${import.meta.env.BASE_URL}images/overlay.png`} alt="6rFlip: маршрут Divine Orb → Mirror of Kalandra → Divine Orb и шаги выбранной связки" width="448" height="692" loading="lazy" />
            <figcaption>Пример расчёта по снимку, не текущие цены.</figcaption>
          </figure>
        </section>

        <section className="getting-started section-width" id="start" aria-labelledby="start-title">
          <div className="section-heading">
            <p className="eyebrow">Первый запуск</p>
            <h2 id="start-title">Три шага до связки.</h2>
          </div>
          <ol className="steps">
            <li><span className="step-number">01</span><div><h3>Запусти 6rFlip</h3><p><a href={releases}>Скачай ZIP</a>, распакуй и открой <span className="filename">6rFlip.exe</span>.</p></div></li>
            <li><span className="step-number">02</span><div><h3>Сними стакан</h3><p>Открой пару на Currency Exchange. Зажми <kbd>Alt</kbd> и нажми <kbd>V</kbd> <span className="quiet">(М в русской раскладке).</span></p></div></li>
            <li><span className="step-number">03</span><div><h3>Сравни маршруты</h3><p>Проверь и подтверди снимок. Добавь другие пары и открой вкладку «Маршруты».</p></div></li>
          </ol>
          <p className="game-requirement">Английский интерфейс игры · оконный режим или окно без рамки</p>
        </section>
      </main>
      <footer className="site-footer section-width">
        <a className="wordmark" href="#top">6rFlip<span className="brand-dot" /></a>
        <div><a href={repository}>GitHub <ArrowUpRight aria-hidden="true" /></a><a href={`${repository}/issues/new`}>Сообщить об ошибке <ArrowUpRight aria-hidden="true" /></a><a href={`${repository}/blob/main/docs/CODE-SIGNING.md`}>Code signing policy</a></div>
      </footer>
    </>
  )
}
export default App
