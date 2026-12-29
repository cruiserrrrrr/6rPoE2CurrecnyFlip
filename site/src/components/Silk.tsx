import { useEffect, useRef } from 'react'

const vertexSource = `
attribute vec2 a_position;
void main() { gl_Position = vec4(a_position, 0.0, 1.0); }
`

// A lit, warped height field: broad folds with a fine woven surface.
const fragmentSource = `
precision highp float;
uniform vec2 u_size;
uniform vec2 u_pointer;
uniform float u_pull;
uniform vec3 u_base;
uniform vec3 u_thread;
float fabric(vec2 p) {
  vec2 d = p - u_pointer;
  float pull = exp(-dot(d,d)*0.7) * u_pull;
  p += d * pull * 0.32;
  p.y += pull * 0.40;
  float bend = sin(p.y*1.25 + p.x*0.35)*0.70;
  return sin(p.x*3.1 + p.y*1.55 + bend)*0.22
    + sin(p.x*6.2 - p.y*1.7 + sin(p.x*1.1))*0.075
    + sin(p.x*12.4 + p.y*2.0 + bend)*0.018;
}
void main() {
  vec2 uv = gl_FragCoord.xy / u_size;
  vec2 p = (uv - 0.5) * vec2(u_size.x/u_size.y, 1.0) * 3.6;
  float e = 0.008;
  float h = fabric(p);
  vec3 n = normalize(vec3((h-fabric(p+vec2(e,0.0)))/e, (h-fabric(p+vec2(0.0,e)))/e, 0.8));
  vec3 light = normalize(vec3(-0.45,0.8,1.0));
  float diffuse = max(dot(n,light),0.0);
  float sheen = pow(max(dot(reflect(-light,n),vec3(0.0,0.0,1.0)),0.0),14.0);
  float warp = 0.5 + 0.5*sin(gl_FragCoord.x*2.2 + h*28.0);
  float weft = 0.5 + 0.5*sin(gl_FragCoord.y*2.2 + h*20.0);
  float weave = (warp*weft-0.25)*0.015;
  float shade = 0.015 + diffuse*diffuse*0.12 + sheen*0.17 + weave;
  float bottom = smoothstep(0.0,0.22,uv.y);
  gl_FragColor = vec4(mix(u_base,u_thread,shade*bottom),1.0);
}
`

function themeRGB(variable: string): number[] {
  const color = getComputedStyle(document.documentElement).getPropertyValue(variable).trim()
  const swatch = document.createElement('canvas').getContext('2d')!
  swatch.fillStyle = color
  swatch.fillRect(0, 0, 1, 1)
  return Array.from(swatch.getImageData(0, 0, 1, 1).data).slice(0, 3).map((v) => v / 255)
}

export function Silk() {
  const canvasRef = useRef<HTMLCanvasElement>(null)
  const fallbackRef = useRef<HTMLCanvasElement>(null)

  useEffect(() => {
    const canvas = canvasRef.current!
    const fallback = fallbackRef.current!
    const base = themeRGB('--background')
    const thread = themeRGB('--muted-foreground')
    const context = fallback.getContext('2d')
    // Static cloth remains available on touch devices and without WebGL.
    if (context) {
      fallback.width = 360
      fallback.height = 240
      const pixels = context.createImageData(360, 240)
      for (let y = 0; y < 240; y++) {
        for (let x = 0; x < 360; x++) {
          const px = x / 360 * 6 - 3
          const py = y / 240 * 3.6 - 1.8
          const fold = Math.cos(px*3.1 + py*1.55 + Math.sin(py*1.25 + px*0.35)*0.7)
          const fine = Math.cos(px*6.2 - py*1.7 + Math.sin(px*1.1))
          const shade = (0.03 + Math.pow((fold+1)/2, 4)*0.15 + (fine+1)*0.016) * Math.min(1,(240-y)/45)
          const i = (y*360+x)*4
          for (let c = 0; c < 3; c++) pixels.data[i+c] = (base[c]+(thread[c]-base[c])*shade)*255
          pixels.data[i+3] = 255
        }
      }
      context.putImageData(pixels, 0, 0)
    }

    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)')
    const finePointer = window.matchMedia('(pointer: fine)')
    const gl = canvas.getContext('webgl', { alpha: false, antialias: false, powerPreference: 'low-power' })
    if (!gl) return
    const shaders: WebGLShader[] = []
    const compile = (type: number, source: string) => {
      const shader = gl.createShader(type)!
      shaders.push(shader)
      gl.shaderSource(shader, source)
      gl.compileShader(shader)
      return shader
    }
    const program = gl.createProgram()!
    gl.attachShader(program, compile(gl.VERTEX_SHADER, vertexSource))
    gl.attachShader(program, compile(gl.FRAGMENT_SHADER, fragmentSource))
    gl.linkProgram(program)
    if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
      shaders.forEach((s) => gl.deleteShader(s))
      gl.deleteProgram(program)
      return
    }
    gl.useProgram(program)
    const buffer = gl.createBuffer()
    gl.bindBuffer(gl.ARRAY_BUFFER, buffer)
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1,-1,3,-1,-1,3]), gl.STATIC_DRAW)
    const position = gl.getAttribLocation(program, 'a_position')
    gl.enableVertexAttribArray(position)
    gl.vertexAttribPointer(position, 2, gl.FLOAT, false, 0, 0)
    const size = gl.getUniformLocation(program, 'u_size')
    const pointer = gl.getUniformLocation(program, 'u_pointer')
    const pull = gl.getUniformLocation(program, 'u_pull')
    gl.uniform3fv(gl.getUniformLocation(program, 'u_base'), base)
    gl.uniform3fv(gl.getUniformLocation(program, 'u_thread'), thread)
    let x = 0, y = 0, strength = 0, targetX = 0, targetY = 0, targetStrength = 0
    let frame = 0, visible = true, lastTime = 0, lost = false
    const draw = () => {
      if (lost) return
      gl.uniform2f(size, canvas.width, canvas.height)
      gl.uniform2f(pointer, x, y)
      gl.uniform1f(pull, strength)
      gl.drawArrays(gl.TRIANGLES, 0, 3)
      canvas.dataset.ready = 'true'
    }
    const animate = (time: number) => {
      frame = 0
      if (!visible || document.hidden || lost) return
      const damping = 1 - Math.exp(-Math.min((time-lastTime)||16, 50)/110)
      lastTime = time
      x += (targetX-x)*damping
      y += (targetY-y)*damping
      strength += (targetStrength-strength)*damping
      draw()
      if (Math.abs(targetX-x)+Math.abs(targetY-y)+Math.abs(targetStrength-strength) > 0.001) frame = requestAnimationFrame(animate)
    }
    const schedule = () => {
      if (!frame && visible && !document.hidden) frame = requestAnimationFrame(animate)
    }
    const resize = () => {
      const rect = canvas.getBoundingClientRect()
      const dpr = Math.min(window.devicePixelRatio || 1, 1.5)
      canvas.width = Math.round(rect.width*dpr)
      canvas.height = Math.round(rect.height*dpr)
      gl.viewport(0,0,canvas.width,canvas.height)
      draw()
    }
    const move = (event: PointerEvent) => {
      if (reduced.matches || !finePointer.matches || event.pointerType === 'touch') return
      const rect = canvas.getBoundingClientRect()
      targetX = ((event.clientX-rect.left)/rect.width - 0.5) * rect.width/rect.height * 3.6
      targetY = (0.5-(event.clientY-rect.top)/rect.height) * 3.6
      targetStrength = 1
      schedule()
    }
    const leave = () => { targetStrength = 0; schedule() }
    const preference = () => {
      if (reduced.matches || !finePointer.matches) {
        cancelAnimationFrame(frame)
        frame = 0
        strength = targetStrength = 0
        draw()
      }
    }
    const visibility = () => { if (!document.hidden) schedule() }
    const observer = new IntersectionObserver(([entry]) => { visible = entry.isIntersecting; if (visible) schedule() })
    observer.observe(canvas)
    const resizeObserver = new ResizeObserver(resize)
    resizeObserver.observe(canvas)
    const parent = canvas.parentElement!
    const contextLost = (event: Event) => { event.preventDefault(); lost = true; canvas.dataset.ready = 'false'; cancelAnimationFrame(frame) }
    parent.addEventListener('pointermove', move)
    parent.addEventListener('pointerleave', leave)
    canvas.addEventListener('webglcontextlost', contextLost)
    reduced.addEventListener('change', preference)
    finePointer.addEventListener('change', preference)
    document.addEventListener('visibilitychange', visibility)
    resize()
    return () => {
      cancelAnimationFrame(frame)
      observer.disconnect()
      resizeObserver.disconnect()
      parent.removeEventListener('pointermove', move)
      parent.removeEventListener('pointerleave', leave)
      canvas.removeEventListener('webglcontextlost', contextLost)
      reduced.removeEventListener('change', preference)
      finePointer.removeEventListener('change', preference)
      document.removeEventListener('visibilitychange', visibility)
      gl.deleteBuffer(buffer)
      shaders.forEach((s) => gl.deleteShader(s))
      gl.deleteProgram(program)
    }
  }, [])

  return <>
    <canvas ref={fallbackRef} className="silk silk-fallback" aria-hidden="true" />
    <canvas ref={canvasRef} className="silk silk-webgl" aria-hidden="true" />
  </>
}
