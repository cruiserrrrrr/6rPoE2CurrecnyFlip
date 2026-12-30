import { useRef, type FocusEvent, type PointerEvent } from 'react'
import { ArrowUpRight } from 'lucide-react'

export function Navigation({ repository }: { repository: string }) {
  const navRef = useRef<HTMLElement>(null)
  const highlightRef = useRef<HTMLSpanElement>(null)
  const highlight = (target: EventTarget | null) => {
    const nav = navRef.current!
    const link = target instanceof Element ? target.closest('a') : null
    const indicator = highlightRef.current!
    if (!link) { indicator.dataset.visible = 'false'; return }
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
    <nav ref={navRef} className="navigation" aria-label="Главная навигация" onPointerMove={move} onPointerLeave={leave} onFocus={event => highlight(event.target)} onBlur={blur}>
      <span ref={highlightRef} className="nav-highlight" aria-hidden="true" />
      <a className="wordmark" href="#top" aria-label="6rFlip — в начало">6rFlip<span className="brand-dot" /></a>
      <div className="nav-links">
        <a href="#app">Прайсчек</a>
        <a href="#exchange">Обмен</a>
        <a href="#start">Как начать</a>
        <a className="nav-github" href={repository}>GitHub <ArrowUpRight aria-hidden="true" /></a>
      </div>
    </nav>
  </header>
}
