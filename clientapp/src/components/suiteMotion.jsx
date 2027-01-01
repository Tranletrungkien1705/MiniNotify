import React, { useEffect, useRef, useSyncExternalStore } from 'react'
import './suiteMotion.css'

const motionQuery = '(prefers-reduced-motion: reduce)'
const mouseQuery = '(hover: hover) and (pointer: fine)'
const subscribers = new Set()
let stopPolicy

// Numeric, stable snapshot for useSyncExternalStore. SSR starts without animation.
export function suiteMotionSnapshot() {
  if (typeof window === 'undefined' || typeof document === 'undefined') return 0
  const root = document.documentElement
  const animate = !document.hidden && !window.matchMedia(motionQuery).matches
  const micro = root.dataset.vcMicro !== 'off' && root.dataset.vm !== 'off' && !root.hasAttribute('data-vm-lite')
  return (animate ? 1 : 0) | (animate && micro ? 2 : 0)
}

function subscribePolicy(notify) {
  subscribers.add(notify)
  if (!stopPolicy && typeof window !== 'undefined') {
    const media = window.matchMedia(motionQuery)
    const publish = () => subscribers.forEach(fn => fn())
    const observer = typeof MutationObserver === 'function' ? new MutationObserver(publish) : null
    media.addEventListener?.('change', publish)
    if (!media.addEventListener) media.addListener?.(publish)
    document.addEventListener('visibilitychange', publish)
    observer?.observe(document.documentElement, { attributes: true, attributeFilter: ['data-vm', 'data-vc-micro', 'data-vm-lite'] })
    stopPolicy = () => {
      media.removeEventListener?.('change', publish)
      if (!media.removeEventListener) media.removeListener?.(publish)
      document.removeEventListener('visibilitychange', publish)
      observer?.disconnect()
    }
  }
  return () => {
    subscribers.delete(notify)
    if (!subscribers.size && stopPolicy) { stopPolicy(); stopPolicy = undefined }
  }
}

export function useSuiteMotionPolicy() {
  return useSyncExternalStore(subscribePolicy, suiteMotionSnapshot, () => 0)
}

const chromeControls = '.vsky-topbar :is(button.vsky-nav-tab, button.vefx-trigger-btn, button.vsky-hamburger, .vsky-brand, button.vc-tb-btn, button.vc-top-btn), [data-suite-action], .tl-link, .tl-todo button, .tl-list button, .vs-keys button, .notify-motion-root button.btn'
export function useSuiteChrome() {
  const rootRef = useRef(null)
  useEffect(() => {
    const root = rootRef.current
    const header = root?.querySelector(':scope > .vsky-topbar')
    if (!root || !header) return undefined
    const rootStyle = document.documentElement.style
    const name = '--suite-chrome-height'
    const original = rootStyle.getPropertyValue(name)
    const measure = () => {
      const value = Math.ceil(header.getBoundingClientRect().height) + 'px'
      if (value !== rootStyle.getPropertyValue(name)) rootStyle.setProperty(name, value)
    }
    measure()
    const size = typeof ResizeObserver === 'function' ? new ResizeObserver(measure) : null
    size?.observe(header)
    window.addEventListener('resize', measure, { passive: true })
    const allowed = window.matchMedia(mouseQuery)
    let frame = 0, target = null, x = 0, y = 0
    function paint() {
      frame = 0
      if (!target?.isConnected || !allowed.matches || !(suiteMotionSnapshot() & 2)) return
      const rect = target.getBoundingClientRect()
      target.style.setProperty('--suite-x', (x - rect.left) + 'px')
      target.style.setProperty('--suite-y', (y - rect.top) + 'px')
    }
    function move(e) {
      if (e.pointerType === 'touch' || !allowed.matches || !(suiteMotionSnapshot() & 2)) return
      target = e.target.closest?.(chromeControls)
      if (!target || !root.contains(target) || target.matches(':disabled,[aria-disabled="true"]')) return
      x = e.clientX; y = e.clientY
      if (!frame) frame = window.requestAnimationFrame(paint)
    }
    const stop = subscribePolicy(() => {
      if (!(suiteMotionSnapshot() & 2) && frame) { window.cancelAnimationFrame(frame); frame = 0 }
    })
    root.addEventListener('pointermove', move, { passive: true })
    return () => {
      stop()
      root.removeEventListener('pointermove', move)
      window.removeEventListener('resize', measure)
      size?.disconnect()
      if (frame) window.cancelAnimationFrame(frame)
      if (original) rootStyle.setProperty(name, original); else rootStyle.removeProperty(name)
    }
  }, [])
  return rootRef
}

/* The caller supplies the real pending label and controls when we unmount. There is
   never a percentage, fake record, timer or automatic retry hidden in this view. */
export function SuitePendingStage({ label, brand, scene = 'data', full = false, compact = false, announce = true, className = '' }) {
  const policy = useSuiteMotionPolicy()
  return (
    <div className={`suite-wait ${full ? 'suite-wait--full' : compact ? 'suite-wait--compact' : 'suite-wait--inline'} ${className}`.trim()} data-suite-animate={(policy & 2) ? 'on' : 'off'}>
      <div className="suite-wait__signal" role={announce ? 'status' : undefined} aria-live={announce ? 'polite' : undefined} aria-atomic={announce ? 'true' : undefined}>
        <svg className="suite-wait__mark" viewBox="0 0 80 80" aria-hidden="true" focusable="false">
          <circle className="suite-wait__track" cx="40" cy="40" r="31" />
          <circle className="suite-wait__arc" cx="40" cy="40" r="31" strokeDasharray="45 150" />
          {scene === 'session' ? <g><path d="M40 22c6 4 10 5 15 6v12c0 8-6 14-15 18-9-4-15-10-15-18V28c5-1 9-2 15-6Z" /><path d="M40 35v9" /><circle cx="40" cy="34" r="2" /></g>
            : scene === 'signal' ? <g><path d="M49 32a9 9 0 0 0-18 0c0 9-4 12-7 15h32c-3-3-7-6-7-15Z"/><path d="M37 53a3 3 0 0 0 6 0"/><path d="M22 30a18 18 0 0 1 5-10m31 10a18 18 0 0 0-5-10"/></g>
            : <g><path d="M26 29h28M26 40h28M26 51h28" /><path className="suite-wait__needle" d="M34 26v6m11 5v6m-9 5v6" /></g>}
        </svg>
        <div className="suite-wait__copy">{brand && <strong>{brand}</strong>}<p>{label}</p></div>
      </div>
    </div>
  )
}
