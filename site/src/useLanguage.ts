import { useEffect, useState } from 'react'
import { content, type Language } from '@/content'

export function useLanguage() {
  const [url, setUrl] = useState(() => new URL(window.location.href))
  const language: Language = url.searchParams.get('lang') === 'ru' ? 'ru' : 'en'
  const copy = content[language]

  const languageHref = (next: Language) => {
    const nextUrl = new URL(url)
    if (next === 'en') nextUrl.searchParams.delete('lang')
    else nextUrl.searchParams.set('lang', next)
    return `${nextUrl.pathname}${nextUrl.search}${nextUrl.hash}`
  }

  const changeLanguage = (next: Language) => {
    const nextUrl = new URL(window.location.href)
    if (next === 'en') nextUrl.searchParams.delete('lang')
    else nextUrl.searchParams.set('lang', next)
    window.history.pushState(window.history.state, '', nextUrl)
    setUrl(nextUrl)
  }

  useEffect(() => {
    const update = () => setUrl(new URL(window.location.href))
    const frame = requestAnimationFrame(() => {
      document.getElementById(window.location.hash.slice(1))?.scrollIntoView({ behavior: 'instant' })
    })
    window.addEventListener('popstate', update)
    window.addEventListener('hashchange', update)
    return () => {
      cancelAnimationFrame(frame)
      window.removeEventListener('popstate', update)
      window.removeEventListener('hashchange', update)
    }
  }, [])

  useEffect(() => {
    document.documentElement.lang = language
    document.title = copy.meta.title
    document.querySelector('meta[name="description"]')?.setAttribute('content', copy.meta.description)
    document.querySelector('meta[property="og:title"]')?.setAttribute('content', copy.meta.title)
    document.querySelector('meta[property="og:description"]')?.setAttribute('content', copy.meta.description)
    const canonical = `https://cruiserrrrrr.github.io/6rPoE2CurrecnyFlip/${language === 'ru' ? '?lang=ru' : ''}`
    document.querySelector('link[rel="canonical"]')?.setAttribute('href', canonical)
    document.querySelector('meta[property="og:url"]')?.setAttribute('content', canonical)
  }, [language, copy])

  return { language, copy, languageHref, changeLanguage }
}
