import { ArrowDown, ArrowUpRight, Download, Star } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Silk } from '@/components/Silk'
import { Cursor } from '@/components/Cursor'
import { Navigation } from '@/components/Navigation'
import { AnimatedHeadline } from '@/components/AnimatedHeadline'
import { useLanguage } from '@/useLanguage'
import './App.css'

const repository = 'https://github.com/cruiserrrrrr/6rPoE2CurrecnyFlip'
const releases = `${repository}/releases`

function App() {
  const { language, copy, languageHref, changeLanguage } = useLanguage()

  return (
    <>
      <a className="skip-link" href="#app">{copy.skipLink}</a>
      <Cursor />
      <Navigation repository={repository} copy={copy.navigation} language={language} languageHref={languageHref} changeLanguage={changeLanguage} />
      <main>
        <section className="hero" id="top" aria-labelledby="hero-title">
          <Silk />
          <div className="hero-content">
            <p className="beta-notice"><span>{copy.hero.beta}</span> {copy.hero.notice}</p>
            <AnimatedHeadline key={language} copy={copy.hero.headline} />
            <p className="hero-description">{copy.hero.description[0]}<br />{copy.hero.description[1]}</p>
            <Button asChild size="lg" className="download-button">
              <a data-cursor-button="true" href={releases}><Download data-icon="inline-start" aria-hidden="true" /> {copy.hero.download}</a>
            </Button>
            <p className="platform">Windows 10 / 11 · x64</p>
          </div>
          <a className="scroll-link" href="#app">{copy.hero.explore} <ArrowDown aria-hidden="true" /></a>
        </section>

        <section className="product product-price section-width" id="app" aria-labelledby="price-title">
          <div className="product-copy">
            <p className="eyebrow">{copy.price.label} <span className="shortcut"><kbd>Ctrl</kbd><span>+</span><kbd>D</kbd></span></p>
            <h2 id="price-title">{copy.price.heading[0]}<br /><span>{copy.price.heading[1]}</span></h2>
            <p className="section-description">{copy.price.description}</p>
            <dl className="features">
              {copy.price.features.map(feature => <div key={feature.title}><dt>{feature.title}</dt><dd>{feature.description}</dd></div>)}
            </dl>
          </div>
          <figure className="app-preview price-preview">
            <img src={`${import.meta.env.BASE_URL}images/price-check.png`} alt={copy.price.imageAlt} width="552" height="771" loading="lazy" draggable={false} />
            <figcaption>{copy.price.caption}</figcaption>
          </figure>
        </section>

        <section className="product product-exchange section-width" id="exchange" aria-labelledby="product-title">
          <div className="product-copy">
            <p className="eyebrow">{copy.exchange.label} <span className="shortcut"><kbd>Alt</kbd><span>+</span><kbd>V</kbd></span></p>
            <h2 id="product-title">{copy.exchange.heading[0]}<br /><span>{copy.exchange.heading[1]}</span></h2>
            <p className="section-description">{copy.exchange.description}</p>
            <dl className="features">
              {copy.exchange.features.map(feature => <div key={feature.title}><dt>{feature.title}</dt><dd>{feature.description}</dd></div>)}
            </dl>
          </div>
          <figure className="app-preview exchange-preview">
            <img src={`${import.meta.env.BASE_URL}images/currency-routes.png`} alt={copy.exchange.imageAlt} width="448" height="681" loading="lazy" draggable={false} />
            <figcaption>{copy.exchange.caption}</figcaption>
          </figure>
        </section>

        <section className="getting-started section-width" id="start" aria-labelledby="start-title">
          <div className="section-heading">
            <p className="eyebrow">{copy.start.label}</p>
            <h2 id="start-title">{copy.start.heading[0]}<br /><span>{copy.start.heading[1]}</span></h2>
            <p className="setup-line"><a href={releases}>{copy.start.download}</a>{copy.start.install}<span className="filename">6rFlip.exe</span>.</p>
          </div>
          <div className="workflows">
            <article>
              <div className="workflow-heading"><h3>{copy.start.priceTitle}</h3><span className="shortcut"><kbd>Ctrl</kbd><span>+</span><kbd>D</kbd></span></div>
              <p>{copy.start.priceDescription}</p>
            </article>
            <article>
              <div className="workflow-heading"><h3>{copy.start.exchangeTitle}</h3><span className="shortcut"><kbd>Alt</kbd><span>+</span><kbd>V</kbd></span></div>
              <p>{copy.start.exchangeDescription}</p>
            </article>
          </div>
          <p className="game-requirement">{copy.start.requirements.map(line => <span key={line}>{line}</span>)}</p>
        </section>
        <aside className="support section-width" aria-label={copy.support.label}>
          <p>{copy.support.title}<span>{copy.support.description}</span></p>
          <a href={repository}><Star aria-hidden="true" /> {copy.support.action} <ArrowUpRight aria-hidden="true" /></a>
        </aside>
      </main>
      <footer className="site-footer section-width">
        <a className="wordmark" href="#top" aria-label={copy.navigation.home}>6rFlip<span className="brand-dot" /></a>
        <div><a href={repository}>GitHub <ArrowUpRight aria-hidden="true" /></a><a href={`${repository}/issues/new`}>{copy.footer.report} <ArrowUpRight aria-hidden="true" /></a></div>
      </footer>
    </>
  )
}
export default App
