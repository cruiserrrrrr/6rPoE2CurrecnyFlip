import { useRef, type FocusEvent, type PointerEvent } from 'react'
import { ArrowUpRight } from 'lucide-react'
import type { Content, Language } from '@/content'

type NavigationProps = {
  repository: string
  copy: Content['navigation']
  language: Language
  languageHref: (language: Language) => string
  changeLanguage: (language: Language) => void
}

export function Navigation({ repository, copy, language, languageHref, changeLanguage }: NavigationProps) {
  const navRef = useRef<HTMLElement>(null)
  const highlightRef = useRef<HTMLSpanElement>(null)
  const highlight = (target: EventTarget | null) => {
    const nav = navRef.current!
    const link = target instanceof Element ? target.closest('[data-cursor-button="true"]') : null
    const indicator = highlightRef.current!
    if (!link || !nav.contains(link)) { indicator.dataset.visible = 'false'; return }
    const box = nav.getBoundingClientRect()
    const rect = link.getBoundingClientRect()
    indicator.style.width = `${rect.width}px`
    indicator.style.transform = `translateX(${rect.left - box.left - 1}px)`
    indicator.dataset.visible = 'true'
  }
  const move = (event: PointerEvent<HTMLElement>) => {
    const nav = navRef.current!
    const rect = nav.getBoundingClientRect()
    nav.style.setProperty('--nav-light-x', `${event.clientX - rect.left}px`)
    nav.style.setProperty('--nav-light-y', `${event.clientY - rect.top}px`)
    highlight(event.target)
  }
  const leave = () => highlight(navRef.current?.contains(document.activeElement) ? document.activeElement : null)
  const blur = (event: FocusEvent<HTMLElement>) => { if (!event.currentTarget.contains(event.relatedTarget)) highlight(null) }

  return <header className="site-header">
    <nav ref={navRef} className="navigation" aria-label={copy.label} onPointerMove={move} onPointerLeave={leave} onFocus={event => highlight(event.target)} onBlur={blur}>
      <span ref={highlightRef} className="nav-highlight" aria-hidden="true" />
      <a data-cursor-button="true" className="wordmark" href="#top" aria-label={copy.home}>6rFlip<span className="brand-dot" /></a>
      <div className="nav-links">
        <a data-cursor-button="true" href="#app">{copy.price}</a>
        <a data-cursor-button="true" href="#exchange">{copy.exchange}</a>
        <a data-cursor-button="true" className="nav-start" href="#start">{copy.start}</a>
        <a data-cursor-button="true" className="nav-github" href={repository}>GitHub <ArrowUpRight aria-hidden="true" /></a>
      </div>
      <div className="language-switch" role="group" aria-label={copy.language}>
        {(['en', 'ru'] as const).map(locale => <a
          key={locale}
          data-cursor-button="true"
          href={languageHref(locale)}
          lang={locale}
          hrefLang={locale}
          aria-label={locale === 'en' ? 'English' : 'Русский'}
          aria-current={language === locale ? 'true' : undefined}
          onClick={event => {
            if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
            event.preventDefault()
            if (locale !== language) changeLanguage(locale)
          }}
        >{locale.toUpperCase()}</a>)}
      </div>
    </nav>
  </header>
}
