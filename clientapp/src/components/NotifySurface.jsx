import React from 'react'
import './notify-surface-v2.css'
export function NotifySurface({family,label,children}){return <section className="mn-surface" data-mn-family={family}><header className="mn-operation-rail"><span className="mn-signal" aria-hidden="true"/><strong>MININOTIFY</strong><span className="mn-rail-divider" aria-hidden="true"/><span>{label}</span></header>{children}</section>}
