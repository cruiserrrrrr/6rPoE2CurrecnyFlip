import { useEffect, useRef } from 'react'

const vertexSource = `
attribute vec2 a_position;
void main() { gl_Position = vec4(a_position, 0.0, 1.0); }
`

// A traveling height field sampled by a fixed halftone screen. The gaps
// between the dots stay empty; only their radius carries the moving folds.
const fragmentSource = `
precision highp float;
uniform vec2 u_size;
uniform vec2 u_pointer;
uniform float u_dpr;
uniform float u_time;
uniform float u_pull;
uniform vec3 u_base;
uniform vec3 u_thread;

float field(vec2 uv) {
  vec2 p = (uv - 0.5) * vec2(u_size.x / u_size.y, 1.0) * 4.0;
  vec2 d = (uv - u_pointer) * vec2(u_size.x / u_size.y, 1.0);
  float influence = exp(-dot(d, d) * 9.0) * u_pull;
  p += vec2(d.y, -d.x) * influence * 2.8;
  p.y += influence * 0.55;
  float t = u_time * 0.22;
  vec2 drift = vec2(sin(p.y * 1.4 - t * 0.7), cos(p.x * 1.15 + t * 0.8));
  p += drift * 0.8;
  p += vec2(sin(p.y * 2.05 + p.x * 0.6 + t), cos(p.x * 1.7 - p.y * 0.65 - t * 0.65)) * 0.46;
  float fold = sin(p.x * 2.65 + p.y * 1.45 + sin(p.y * 2.1 - t) * 1.35 + t * 0.9);
  float cross = cos(p.y * 3.4 - p.x * 1.3 + sin(p.x * 1.9 + t * 0.6) * 1.2 - t * 0.75);
  float tide = sin(p.y * 2.3 + t * 1.35) * 0.12;
  return clamp(0.47 + fold * 0.34 + cross * 0.22 + tide, 0.0, 1.0);
}
void main() {
  float pitch = 4.24 * u_dpr;
  vec2 pixel = gl_FragCoord.xy;
  mat2 screenRotation = mat2(0.707107, -0.707107, 0.707107, 0.707107);
  vec2 grid = screenRotation * pixel;
  vec2 cell = (floor(grid / pitch) + 0.5) * pitch;
  vec2 center = vec2(cell.x - cell.y, cell.x + cell.y) * 0.707107;
  float tone = field(center / u_size);
  float radius = (0.14 + pow(tone, 1.25) * 1.72) * u_dpr;
  float ink = 1.0 - smoothstep(radius - 0.3 * u_dpr, radius + 0.3 * u_dpr, length(pixel - center));
  vec2 uv = pixel / u_size;
  float bottomFade = smoothstep(0.0, 0.54, uv.y);
  gl_FragColor = vec4(mix(u_base, u_thread, ink * bottomFade), 1.0);
}
`

function themeRGB(variable: string): number[] {
  const swatch = document.createElement('canvas').getContext('2d')!
  swatch.fillStyle = getComputedStyle(document.documentElement).getPropertyValue(variable).trim()
  swatch.fillRect(0, 0, 1, 1)
  return Array.from(swatch.getImageData(0, 0, 1, 1).data).slice(0, 3).map((value) => value / 255)
}

export function Silk() {
  const canvasRef = useRef<HTMLCanvasElement>(null)
  const fallbackRef = useRef<HTMLCanvasElement>(null)

  useEffect(() => {
    const canvas = canvasRef.current!
    const fallback = fallbackRef.current!
    const base = themeRGB('--background')
    const muted = themeRGB('--muted-foreground')
    const accent = themeRGB('--primary')
    const thread = base.map((value, i) => value + (muted[i] * 0.75 + accent[i] * 0.25 - value) * 0.51)
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)')
    const finePointer = window.matchMedia('(pointer: fine)')
    const context = fallback.getContext('2d')
    const gl = canvas.getContext('webgl', { alpha: false, antialias: false, powerPreference: 'low-power' })
    const shaders: WebGLShader[] = []
    let program: WebGLProgram | null = null
    let buffer: WebGLBuffer | null = null
    let ready = false
    let lost = false
    let dpr = 1
    let frame = 0
    let visible = true
    let previousTime = 0
    let elapsed = 0
    let x = 0.5, y = 0.5, strength = 0
    let targetX = 0.5, targetY = 0.5, targetStrength = 0

    if (gl) {
      const compile = (type: number, source: string) => {
        const shader = gl.createShader(type)!
        shaders.push(shader)
        gl.shaderSource(shader, source)
        gl.compileShader(shader)
        return shader
      }
      program = gl.createProgram()!
      gl.attachShader(program, compile(gl.VERTEX_SHADER, vertexSource))
      gl.attachShader(program, compile(gl.FRAGMENT_SHADER, fragmentSource))
      gl.linkProgram(program)
      ready = !!gl.getProgramParameter(program, gl.LINK_STATUS)
      if (ready) {
        gl.useProgram(program)
        buffer = gl.createBuffer()
        gl.bindBuffer(gl.ARRAY_BUFFER, buffer)
        gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW)
        const position = gl.getAttribLocation(program, 'a_position')
        gl.enableVertexAttribArray(position)
        gl.vertexAttribPointer(position, 2, gl.FLOAT, false, 0, 0)
        gl.uniform3fv(gl.getUniformLocation(program, 'u_base'), base)
        gl.uniform3fv(gl.getUniformLocation(program, 'u_thread'), thread)
      }
    }
    const uniform = (name: string) => gl && program ? gl.getUniformLocation(program, name) : null
    const uniforms = { size: uniform('u_size'), pointer: uniform('u_pointer'), dpr: uniform('u_dpr'), time: uniform('u_time'), pull: uniform('u_pull') }

    const draw = () => {
      if (!gl || !ready || lost) return
      gl.uniform2f(uniforms.size, canvas.width, canvas.height)
      gl.uniform2f(uniforms.pointer, x, y)
      gl.uniform1f(uniforms.dpr, dpr)
      gl.uniform1f(uniforms.time, elapsed)
      gl.uniform1f(uniforms.pull, strength)
      gl.drawArrays(gl.TRIANGLES, 0, 3)
      canvas.dataset.ready = 'true'
    }
    const drawFallback = (width: number, height: number) => {
      if (!context) return
      fallback.width = Math.round(width * dpr)
      fallback.height = Math.round(height * dpr)
      context.setTransform(dpr, 0, 0, dpr, 0, 0)
      context.fillStyle = `rgb(${base.map(value => Math.round(value * 255)).join(',')})`
      context.fillRect(0, 0, width, height)
      const ink = thread.map(value => Math.round(value * 255)).join(',')
      for (let row = 0; row * 3 < height; row++) {
        const py = row * 3
        const fade = Math.min(1, (height - py) / (height * 0.54))
        context.fillStyle = `rgba(${ink},${fade * fade * (3 - 2 * fade)})`
        for (let column = 0; column * 6 < width; column++) {
          const px = (column + (row % 2) * 0.5) * 6
          const u = (px / width - 0.5) * width / height * 4
          const v = (0.5 - py / height) * 4
          const bent = u + Math.sin(v * 1.4) * 0.8
          const tone = Math.max(0, Math.min(1, 0.47 + Math.sin(bent * 2.65 + v * 1.45 + Math.sin(v * 2.1) * 1.35) * 0.34 + Math.cos(v * 3.4 - bent * 1.3) * 0.22))
          context.beginPath()
          context.arc(px, py, 0.14 + Math.pow(tone, 1.25) * 1.72, 0, Math.PI * 2)
          context.fill()
        }
      }
    }
    const stop = () => { cancelAnimationFrame(frame); frame = 0; previousTime = 0 }
    const animate = (time: number) => {
      frame = 0
      if (!visible || document.hidden || lost || reduced.matches || !ready) return
      const delta = Math.min(previousTime ? (time - previousTime) / 1000 : 1 / 60, 0.05)
      previousTime = time
      elapsed += delta
      const damping = 1 - Math.exp(-delta / 0.18)
      x += (targetX - x) * damping
      y += (targetY - y) * damping
      strength += (targetStrength - strength) * damping
      draw()
      frame = requestAnimationFrame(animate)
    }
    const schedule = () => {
      if (!frame && ready && !lost && visible && !document.hidden && !reduced.matches) frame = requestAnimationFrame(animate)
    }
    const resize = () => {
      const rect = canvas.getBoundingClientRect()
      if (!rect.width || !rect.height) return
      dpr = Math.min(window.devicePixelRatio || 1, 1.5)
      canvas.width = Math.round(rect.width * dpr)
      canvas.height = Math.round(rect.height * dpr)
      drawFallback(rect.width, rect.height)
      if (gl && ready && !lost) { gl.viewport(0, 0, canvas.width, canvas.height); draw() }
      schedule()
    }
    const move = (event: PointerEvent) => {
      if (reduced.matches || !finePointer.matches || event.pointerType === 'touch') return
      const rect = canvas.getBoundingClientRect()
      targetX = (event.clientX - rect.left) / rect.width
      targetY = 1 - (event.clientY - rect.top) / rect.height
      targetStrength = event.clientY >= rect.top && event.clientY <= rect.bottom ? 1 : 0
    }
    const leave = () => { targetStrength = 0 }
    const preference = () => {
      if (reduced.matches) {
        stop()
        strength = targetStrength = 0
        draw()
      } else schedule()
    }
    const visibility = () => { if (document.hidden) stop(); else schedule() }
    const observer = new IntersectionObserver(([entry]) => { visible = entry.isIntersecting; if (visible) schedule(); else stop() })
    observer.observe(canvas)
    const resizeObserver = new ResizeObserver(resize)
    resizeObserver.observe(canvas)
    const contextLost = (event: Event) => { event.preventDefault(); lost = true; canvas.dataset.ready = 'false'; stop() }
    window.addEventListener('pointermove', move, { passive: true })
    document.documentElement.addEventListener('pointerleave', leave)
    canvas.addEventListener('webglcontextlost', contextLost)
    reduced.addEventListener('change', preference)
    document.addEventListener('visibilitychange', visibility)
    resize()
    return () => {
      stop()
      observer.disconnect()
      resizeObserver.disconnect()
      window.removeEventListener('pointermove', move)
      document.documentElement.removeEventListener('pointerleave', leave)
      canvas.removeEventListener('webglcontextlost', contextLost)
      reduced.removeEventListener('change', preference)
      document.removeEventListener('visibilitychange', visibility)
      if (gl) { gl.deleteBuffer(buffer); shaders.forEach(shader => gl.deleteShader(shader)); gl.deleteProgram(program) }
    }
  }, [])

  return <>
    <canvas ref={fallbackRef} className="silk silk-fallback" aria-hidden="true" />
    <canvas ref={canvasRef} className="silk silk-webgl" aria-hidden="true" />
  </>
}
