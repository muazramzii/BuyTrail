import { useEffect, useRef, useState, type RefObject } from 'react'

/** Reports whether an element scrolls sideways, so it can take keyboard focus only when there is something to scroll. */
export function useScrollable<T extends HTMLElement>() {
  const ref = useRef<T>(null)
  const [scrolls, setScrolls] = useState(false)
  useEffect(() => {
    const element = ref.current
    if (!element || typeof ResizeObserver === 'undefined') return
    const observer = new ResizeObserver(() => setScrolls(element.scrollWidth > element.clientWidth + 1 && getComputedStyle(element).overflowX !== 'visible'))
    observer.observe(element)
    if (element.firstElementChild) observer.observe(element.firstElementChild)
    return () => observer.disconnect()
  }, [])
  return [ref, scrolls] as const
}

/** Scrolls a strip of links or tabs so the chosen one shows on a narrow screen. */
export function useCurrentInView<T extends HTMLElement>(key: string | number, ref: RefObject<T | null>) {
  useEffect(() => {
    const here = ref.current?.querySelector('[data-current], [aria-selected="true"], [aria-pressed="true"], [aria-current="page"]')
    if (here) ref.current!.scrollLeft += here.getBoundingClientRect().left - ref.current!.getBoundingClientRect().left - 48
  }, [key])
}
