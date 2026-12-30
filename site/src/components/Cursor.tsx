import { useEffect, useRef } from 'react'

const buttonTarget = 'button:not(:disabled), [data-cursor-button="true"]'

export function Cursor() {
  const cursorRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const cursor = cursorRef.current!
    const fine = matchMedia('(hover: hover) and (pointer: fine)')
    const reduced = matchMedia('(prefers-reduced-motion: reduce)')
    let target: HTMLElement | null = null
    let frame = 0
    let lastTime = 0
    let active = false
    let mx = -100, my = -100
    const state = { x: -100, y: -100, width: 26, height: 26, radius: 13 }
    const allowed = () => fine.matches && !reduced.matches
    const hide = () => {
      active = false
      cursor.dataset.visible = 'false'
      document.documentElement.classList.remove('has-custom-cursor')
      cancelAnimationFrame(frame)
      frame = 0
      lastTime = 0
    }
    const animate = (time: number) => {
      frame = 0
      if (!active || !allowed()) return
      let tx = mx, ty = my, width = 26, height = 26, radius = 13
      if (target?.isConnected) {
        const rect = target.getBoundingClientRect()
        const pad = target.closest('.navigation') ? 0 : 4
        tx = rect.left + rect.width / 2
        ty = rect.top + rect.height / 2
        width = rect.width + pad * 2
        height = rect.height + pad * 2
        radius = target.closest('.navigation') ? height / 2 : Math.max(8, parseFloat(getComputedStyle(target).borderRadius) || 8) + pad
      }
      const dt = Math.min(lastTime ? time - lastTime : 16, 50)
      lastTime = time
      const damping = 1 - Math.exp(-dt / 72)
      const destination = { x: tx, y: ty, width, height, radius }
      let distance = 0
      for (const key of Object.keys(state) as (keyof typeof state)[]) {
        state[key] += (destination[key] - state[key]) * damping
        distance += Math.abs(destination[key] - state[key])
      }
      cursor.style.transform = `translate3d(${state.x}px,${state.y}px,0) translate(-50%,-50%)`
      cursor.style.width = `${state.width}px`
      cursor.style.height = `${state.height}px`
      cursor.style.borderRadius = `${state.radius}px`
      if (distance > 0.02) frame = requestAnimationFrame(animate)
    }
    const schedule = () => { if (!frame) frame = requestAnimationFrame(animate) }
    const move = (event: PointerEvent) => {
      if (!allowed() || event.pointerType === 'touch') { hide(); return }
      mx = event.clientX
      my = event.clientY
      target = event.target instanceof Element ? event.target.closest<HTMLElement>(buttonTarget) : null
      if (!active) {
        state.x = mx
        state.y = my
        active = true
        cursor.dataset.visible = 'true'
        document.documentElement.classList.add('has-custom-cursor')
      }
      schedule()
    }
    const bounds = () => {
      if (!active) return
      target = document.elementFromPoint(mx, my)?.closest<HTMLElement>(buttonTarget) ?? null
      schedule()
    }
    const keyboard = (event: KeyboardEvent) => { if (event.key === 'Tab') hide() }
    const preference = () => { if (!allowed()) hide() }
    window.addEventListener('pointermove', move, { passive: true })
    document.documentElement.addEventListener('pointerleave', hide)
    window.addEventListener('blur', hide)
    window.addEventListener('scroll', bounds, { passive: true })
    window.addEventListener('resize', bounds)
    window.addEventListener('keydown', keyboard)
    fine.addEventListener('change', preference)
    reduced.addEventListener('change', preference)
    return () => {
      hide()
      window.removeEventListener('pointermove', move)
      document.documentElement.removeEventListener('pointerleave', hide)
      window.removeEventListener('blur', hide)
      window.removeEventListener('scroll', bounds)
      window.removeEventListener('resize', bounds)
      window.removeEventListener('keydown', keyboard)
      fine.removeEventListener('change', preference)
      reduced.removeEventListener('change', preference)
    }
  }, [])

  return <div ref={cursorRef} className="custom-cursor" aria-hidden="true" />
}
