import { useEffect, useRef, useState } from 'react'

const phrases = ['цену предметов', 'флипы валют', 'цепочки обмена']

export function AnimatedHeadline() {
  const [text, setText] = useState(phrases[0])
  const headingRef = useRef<HTMLHeadingElement>(null)

  useEffect(() => {
    const reduced = matchMedia('(prefers-reduced-motion: reduce)')
    let timer: ReturnType<typeof setTimeout> | undefined
    let index = 0
    let count = phrases[0].length
    let deleting = true
    let visible = true
    const stop = () => { clearTimeout(timer); timer = undefined }
    const tick = () => {
      timer = undefined
      if (reduced.matches || document.hidden || !visible) return
      count += deleting ? -1 : 1
      setText(phrases[index].slice(0, count))
      let delay = deleting ? 38 : 76
      if (count === 0) {
        deleting = false
        index = (index + 1) % phrases.length
        delay = 220
      } else if (count === phrases[index].length) {
        deleting = true
        delay = 3100
      }
      timer = setTimeout(tick, delay)
    }
    const start = () => {
      if (!timer && !reduced.matches && !document.hidden && visible) timer = setTimeout(tick, 3100)
    }
    const preference = () => {
      stop()
      if (reduced.matches) { index = 0; count = phrases[0].length; deleting = true; setText(phrases[0]) }
      else start()
    }
    const visibility = () => { if (document.hidden) stop(); else start() }
    const observer = new IntersectionObserver(([entry]) => { visible = entry.isIntersecting; if (visible) start(); else stop() })
    observer.observe(headingRef.current!)
    reduced.addEventListener('change', preference)
    document.addEventListener('visibilitychange', visibility)
    start()
    return () => {
      stop()
      observer.disconnect()
      reduced.removeEventListener('change', preference)
      document.removeEventListener('visibilitychange', visibility)
    }
  }, [])

  return <h1 id="hero-title" ref={headingRef}>
    <span className="sr-only">Проверяй цену предметов, флипы валют и цепочки обмена прямо в PoE2</span>
    <span className="headline-visual" aria-hidden="true">
      <span className="headline-line">Проверяй</span>
      <span className="headline-line headline-live"><span>{text}</span><span className="type-caret" /></span>
      <span className="headline-line headline-muted">прямо в PoE2</span>
    </span>
  </h1>
}
