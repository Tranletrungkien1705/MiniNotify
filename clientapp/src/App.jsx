import React, { useEffect, useMemo, useState } from 'react'
import { Routes, Route, NavLink, Outlet, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { api, fmtDateTime, CHANNELS, NSTATUS, parseLogs } from './api'

const Icon = ({ name, size = 16 }) => {
  const p = { width: size, height: size, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', strokeWidth: 2, strokeLinecap: 'round', strokeLinejoin: 'round', 'aria-hidden': true }
  switch (name) {
    case 'brand': return <svg {...p}><path d="M18 8A6 6 0 0 0 6 8c0 7-3 9-3 9h18s-3-2-3-9" /><path d="M13.73 21a2 2 0 0 1-3.46 0" /></svg>
    case 'dash': return <svg {...p}><rect x="3" y="3" width="7" height="9" rx="1" /><rect x="14" y="3" width="7" height="5" rx="1" /><rect x="14" y="12" width="7" height="9" rx="1" /><rect x="3" y="16" width="7" height="5" rx="1" /></svg>
    case 'send': return <svg {...p}><line x1="22" y1="2" x2="11" y2="13" /><polygon points="22 2 15 22 11 13 2 9 22 2" /></svg>
    case 'list': return <svg {...p}><line x1="8" y1="6" x2="21" y2="6" /><line x1="8" y1="12" x2="21" y2="12" /><line x1="8" y1="18" x2="21" y2="18" /><line x1="3" y1="6" x2="3.01" y2="6" /><line x1="3" y1="12" x2="3.01" y2="12" /><line x1="3" y1="18" x2="3.01" y2="18" /></svg>
    case 'tpl': return <svg {...p}><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" /><polyline points="14 2 14 8 20 8" /><line x1="16" y1="13" x2="8" y2="13" /><line x1="16" y1="17" x2="8" y2="17" /></svg>
    case 'check': return <svg {...p}><polyline points="20 6 9 17 4 12" /></svg>
    case 'alert': return <svg {...p}><circle cx="12" cy="12" r="10" /><line x1="12" y1="8" x2="12" y2="12" /><line x1="12" y1="16" x2="12.01" y2="16" /></svg>
    case 'search': return <svg {...p}><circle cx="11" cy="11" r="8" /><line x1="21" y1="21" x2="16.65" y2="16.65" /></svg>
    case 'menu': return <svg {...p}><line x1="3" y1="12" x2="21" y2="12" /><line x1="3" y1="6" x2="21" y2="6" /><line x1="3" y1="18" x2="21" y2="18" /></svg>
    case 'ext': return <svg {...p}><path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6" /><polyline points="15 3 21 3 21 9" /><line x1="10" y1="14" x2="21" y2="3" /></svg>
    case 'plus': return <svg {...p}><line x1="12" y1="5" x2="12" y2="19" /><line x1="5" y1="12" x2="19" y2="12" /></svg>
    case 'excel': return <svg {...p}><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" /><polyline points="14 2 14 8 20 8" /><line x1="9" y1="13" x2="15" y2="19" /><line x1="15" y1="13" x2="9" y2="19" /></svg>
    case 'pdf': return <svg {...p}><polyline points="6 9 6 2 18 2 18 9" /><path d="M6 18H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2" /><rect x="6" y="14" width="12" height="8" /></svg>
    case 'close': return <svg {...p}><line x1="18" y1="6" x2="6" y2="18" /><line x1="6" y1="6" x2="18" y2="18" /></svg>
    default: return <svg {...p}><circle cx="12" cy="12" r="9" /></svg>
  }
}

function Badge({ text, css }) { return <span className={`badge ${css || 'secondary'}`}>{text}</span> }
function Flash({ msg }) { return msg ? <div className={`flash ${msg.ok ? 'ok' : 'err'}`}>{msg.text}</div> : null }
function Field({ label, children }) { return <div style={{ flex: 1, minWidth: 0 }}><label>{label}</label>{children}</div> }

function Drawer({ title, subtitle, badge, onClose, children, footer }) {
  useEffect(() => {
    const h = (e) => { if (e.key === 'Escape') onClose() }
    window.addEventListener('keydown', h)
    return () => window.removeEventListener('keydown', h)
  }, [onClose])
  return (
    <div className="drawer-bg" onClick={onClose}>
      <aside className="drawer-panel" role="dialog" aria-modal="true" onClick={e => e.stopPropagation()}>
        <div className="drawer-head">
          <div>
            <div className="row" style={{ gap: 8 }}>
              <h2 className="drawer-title">{title}</h2>
              {badge}
            </div>
            {subtitle && <div className="drawer-sub">{subtitle}</div>}
          </div>
          <button type="button" className="btn gray xs" onClick={onClose} aria-label="Đóng chi tiết"><Icon name="close" size={14} /></button>
        </div>
        <div className="drawer-body">{children}</div>
        {footer && <div className="drawer-foot">{footer}</div>}
      </aside>
    </div>
  )
}

const MODULES = [
  {
    key: 'overview', label: 'Tổng quan', icon: 'dash', path: '/',
    match: (p) => p === '/',
    subs: [{ to: '/', label: 'Bảng điều khiển', icon: 'dash', end: true }]
  },
  {
    key: 'ops', label: 'Vận hành gửi tin', icon: 'send', path: '/notifications',
    match: (p) => p.startsWith('/notifications') || p.startsWith('/send'),
    subs: [
      { to: '/notifications', label: 'Nhật ký thông báo', icon: 'list' },
      { to: '/send', label: 'Gửi thông báo mới', icon: 'send' }
    ]
  },
  {
    key: 'templates', label: 'Cấu hình mẫu', icon: 'tpl', path: '/templates',
    match: (p) => p.startsWith('/templates'),
    subs: [{ to: '/templates', label: 'Mẫu {{placeholder}}', icon: 'tpl' }]
  }
]

function Layout() {
  const loc = useLocation()
  const nav = useNavigate()
  const [collapsed, setCollapsed] = useState(false)
  const [subFilter, setSubFilter] = useState('')
  const [cmdOpen, setCmdOpen] = useState(false)
  const [cmdQ, setCmdQ] = useState('')

  const activeMod = useMemo(() => MODULES.find(m => m.match(loc.pathname)) || MODULES[0], [loc.pathname])
  const activeSub = useMemo(() => activeMod.subs.find(s => s.to === loc.pathname) || activeMod.subs[0], [activeMod, loc.pathname])

  useEffect(() => {
    const h = (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault(); setCmdOpen(o => !o); setCmdQ('')
      } else if (e.key === 'Escape') {
        setCmdOpen(false)
      }
    }
    window.addEventListener('keydown', h)
    return () => window.removeEventListener('keydown', h)
  }, [])

  const cmdItems = useMemo(() => {
    const all = [
      { label: 'Bảng điều khiển gửi thông báo', cat: 'Tổng quan', to: '/' },
      { label: 'Nhật ký thông báo & Retry Logs', cat: 'Vận hành', to: '/notifications' },
      { label: 'Gửi thông báo trực tiếp / Webhook', cat: 'Vận hành', to: '/send' },
      { label: 'Gửi hàng loạt (Audience Batch)', cat: 'Vận hành', to: '/send?mode=batch' },
      { label: 'Mẫu thông báo {{placeholder}}', cat: 'Cấu hình', to: '/templates' }
    ]
    const q = cmdQ.trim().toLowerCase()
    return q ? all.filter(x => x.label.toLowerCase().includes(q) || x.cat.toLowerCase().includes(q)) : all
  }, [cmdQ])

  const filteredSubs = activeMod.subs.filter(s => !subFilter || s.label.toLowerCase().includes(subFilter.toLowerCase()))

  return (
    <div className="vc-shell">
      <header className="vc-topbar">
        <div className="vc-brand" onClick={() => nav('/')}>
          <div className="vc-brand-mark"><Icon name="brand" size={18} /></div>
          <div>
            <div className="vc-brand-name">MiniNotify</div>
            <div className="vc-brand-sub">Hub thông báo đa kênh</div>
          </div>
        </div>

        <nav className="vc-top-tabs" aria-label="Phân hệ chính">
          {MODULES.map(m => (
            <button key={m.key} type="button" className={`vc-top-tab ${activeMod.key === m.key ? 'active' : ''}`} onClick={() => nav(m.path)}>
              <Icon name={m.icon} size={15} />
              <span>{m.label}</span>
            </button>
          ))}
        </nav>

        <div className="vc-top-right">
          <button type="button" className="vc-top-btn" onClick={() => { setCmdOpen(true); setCmdQ('') }}>
            <Icon name="search" size={14} />
            <span>Tìm nhanh</span>
            <span className="vc-kbd">Ctrl+K</span>
          </button>
          <a className="vc-top-btn" href="https://minisso.onrender.com/portal" target="_blank" rel="noopener noreferrer">
            <span>Portal</span>
            <Icon name="ext" size={13} />
          </a>
        </div>
      </header>

      <div className="vc-body">
        <aside className={`vc-sidebar ${collapsed ? 'collapsed' : ''}`}>
          <div className="vc-sidebar-head">
            <span className="vc-sidebar-title">{activeMod.label}</span>
            <button type="button" className="vc-collapse-btn" onClick={() => setCollapsed(c => !c)} aria-label="Thu gọn menu">
              <Icon name="menu" size={15} />
            </button>
          </div>
          <div className="vc-sidebar-search">
            <input placeholder="Lọc chức năng..." value={subFilter} onChange={e => setSubFilter(e.target.value)} />
          </div>
          <nav className="vc-subnav" aria-label="Menu phân hệ">
            {filteredSubs.map(s => (
              <NavLink key={s.to} to={s.to} end={s.end} className={({ isActive }) => `vc-sublink ${isActive ? 'active' : ''}`}>
                <Icon name={s.icon} size={16} />
                <span>{s.label}</span>
              </NavLink>
            ))}
          </nav>
          <div className="vc-sidebar-foot">
            <span>VinaCore Notify</span>
            <span className="badge primary">5 Kênh</span>
          </div>
        </aside>

        <main className="vc-main">
          <div className="vc-subbar">
            <div className="breadcrumb">
              <span>{activeMod.label}</span>
              <span>/</span>
              <strong>{activeSub?.label}</strong>
            </div>
            <div className="row" style={{ gap: 8 }}>
              <button type="button" className="btn ghost sm" onClick={() => api.exportNotificationsXlsx().catch(e => alert(e.message))}><Icon name="excel" size={14} /> Xuất Excel (.xlsx)</button>
              <button type="button" className="btn ghost sm" onClick={() => api.exportNotificationsPdf().catch(e => alert(e.message))}><Icon name="pdf" size={14} /> In / Tải PDF</button>
              <button type="button" className="btn ghost sm" onClick={() => nav('/templates')}><Icon name="tpl" size={14} /> Quản lý mẫu</button>
              <button type="button" className="btn sm" onClick={() => nav('/send')}><Icon name="send" size={14} /> Gửi thông báo</button>
            </div>
          </div>
          <div className="content-body"><Outlet /></div>
        </main>
      </div>

      {cmdOpen && (
        <div className="modal-bg" onClick={() => setCmdOpen(false)}>
          <div className="modal cmd-modal" onClick={e => e.stopPropagation()}>
            <input autoFocus className="cmd-input" placeholder="Tìm nhật ký, mẫu tin, gửi hàng loạt..." value={cmdQ} onChange={e => setCmdQ(e.target.value)} />
            <div className="cmd-list">
              {cmdItems.map((it, i) => (
                <button key={i} type="button" className="cmd-item" onClick={() => { setCmdOpen(false); nav(it.to) }}>
                  <span>{it.label}</span>
                  <span className="pill">{it.cat}</span>
                </button>
              ))}
            </div>
          </div>
        </div>
      )}
    </div>
  )
}

/* ── 1. Dashboard ──────────────────────────────────────────────────────────── */
function Dashboard() {
  const [d, setD] = useState(null)
  const [rows, setRows] = useState([])
  const [selected, setSelected] = useState(null)

  const load = async () => {
    const [rd, rn] = await Promise.all([api.dashboard(), api.notifications()])
    setD(rd.data); setRows(rn.data)
  }
  useEffect(() => { load() }, [])

  if (!d) return <div className="card muted">Đang tải tổng quan thông báo…</div>

  const maxChan = Math.max(1, ...d.byChannel.map(x => x.count))
  const maxStat = Math.max(1, d.sent, d.delivered, d.failed)

  return (
    <>
      <div className="kpi-grid">
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Tổng thông báo</span><div className="kpi-icon"><Icon name="send" size={17} /></div></div>
          <div className="kpi-val">{d.total}</div>
          <div className="kpi-sub"><span>Email · SMS · Zalo · Push · Webhook</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Đã gửi đi (Sent)</span><div className="kpi-icon"><Icon name="list" size={17} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--info)' }}>{d.sent}</div>
          <div className="kpi-sub"><span>Chờ xác nhận giao nhận</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Đã đến người nhận</span><div className="kpi-icon"><Icon name="check" size={17} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--ok)' }}>{d.delivered}</div>
          <div className="kpi-sub"><span>Tỷ lệ hoàn tất</span><span className="delta-up">{d.total ? Math.round((d.delivered / d.total) * 100) : 0}%</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Thất bại / Cần retry</span><div className="kpi-icon"><Icon name="alert" size={17} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--err)' }}>{d.failed}</div>
          <div className="kpi-sub"><span>Hỗ trợ gửi lại 1 chạm</span></div>
        </div>
      </div>

      <div className="charts-grid">
        <div className="card">
          <div className="card-header"><h2 className="card-title">Lưu lượng theo kênh gửi</h2><span className="pill">{d.byChannel.length} kênh hoạt động</span></div>
          <svg viewBox="0 0 460 150" style={{ width: '100%', height: 155 }} role="img" aria-label="Lưu lượng theo kênh">
            {d.byChannel.map((x, i) => {
              const y = 12 + i * 28
              const w = Math.max(10, (x.count / maxChan) * 260)
              return (
                <g key={x.channel}>
                  <text x="4" y={y + 14} fontSize="12" fill="#475569" fontWeight="600">{x.channel}</text>
                  <rect x="95" y={y + 3} width="260" height="15" rx="5" fill="#f0fdfa" />
                  <rect x="95" y={y + 3} width={w} height="15" rx="5" fill="#0f766e" />
                  <text x="370" y={y + 14} fontSize="12" fill="#0f172a" fontWeight="700">{x.count} tin</text>
                </g>
              )
            })}
            {d.byChannel.length === 0 && <text x="12" y="40" fontSize="13" fill="#64748b">Chưa có dữ liệu kênh gửi.</text>}
          </svg>
        </div>

        <div className="card">
          <div className="card-header"><h2 className="card-title">Phễu trạng thái giao nhận</h2></div>
          <svg viewBox="0 0 360 150" style={{ width: '100%', height: 155 }} role="img" aria-label="Phễu trạng thái">
            {[
              { lbl: 'Đã nhận', v: d.delivered, c: '#059669' },
              { lbl: 'Đã gửi', v: d.sent, c: '#0284c7' },
              { lbl: 'Thất bại', v: d.failed, c: '#dc2626' }
            ].map((b, i) => (
              <g key={b.lbl}>
                <text x="4" y={20 + i * 38 + 13} fontSize="12" fill="#475569" fontWeight="600">{b.lbl}</text>
                <rect x="95" y={20 + i * 38} width="190" height="17" rx="5" fill="#f1f5f9" />
                <rect x="95" y={20 + i * 38} width={Math.max(8, (b.v / maxStat) * 190)} height="17" rx="5" fill={b.c} />
                <text x="298" y={20 + i * 38 + 13} fontSize="12" fill="#0f172a" fontWeight="700">{b.v}</text>
              </g>
            ))}
          </svg>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <div>
            <h2 className="card-title">Thông báo gần đây</h2>
            <span className="muted">Nhấp vào dòng để xem nội dung, Delivery/Retry Logs & thao tác gửi lại</span>
          </div>
          <div className="row" style={{ gap: 8 }}>
            <button type="button" className="btn ghost sm" onClick={() => api.exportNotificationsXlsx().catch(e => alert(e.message))}><Icon name="excel" size={14} /> Xuất Excel (.xlsx)</button>
            <button type="button" className="btn ghost sm" onClick={() => api.exportNotificationsPdf().catch(e => alert(e.message))}><Icon name="pdf" size={14} /> In / Tải PDF</button>
          </div>
        </div>
        <div className="table-wrap">
          <table>
            <thead><tr><th>Kênh</th><th>Người nhận</th><th>Tiêu đề / Nội dung</th><th>Nhà cung cấp</th><th>Trạng thái</th><th>Thời gian</th><th></th></tr></thead>
            <tbody>
              {rows.slice(0, 8).map(n => (
                <tr key={n.id} className="clickable" onClick={() => setSelected(n)}>
                  <td><span className="badge primary">{n.channelText}</span></td>
                  <td className="mono">{n.toAddress}</td>
                  <td style={{ maxWidth: 280 }}>{n.subject ? <strong>{n.subject}</strong> : ''} <span className="muted">{n.body?.slice(0, 55)}</span></td>
                  <td className="muted">{n.provider || '—'}{n.retryCount > 0 ? ` · retry ${n.retryCount}` : ''}</td>
                  <td><Badge text={n.statusText} css={n.statusCss} /></td>
                  <td className="muted tnum">{fmtDateTime(n.createdAt)}</td>
                  <td className="right"><span className="row-arrow">›</span></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {selected && <NotificationDetailDrawer n={selected} onClose={() => setSelected(null)} onChanged={load} />}
    </>
  )
}

/* ── 2. Notifications & Detail Drawer with Retry Logs ──────────────────────── */
function Notifications() {
  const [rows, setRows] = useState([])
  const [status, setStatus] = useState('')
  const [channel, setChannel] = useState('')
  const [selected, setSelected] = useState(null)

  const load = async () => {
    const r = await api.notifications(status === '' ? null : Number(status), channel === '' ? null : Number(channel))
    setRows(r.data)
    if (selected) {
      const u = r.data.find(x => x.id === selected.id)
      if (u) setSelected(u)
    }
  }
  useEffect(() => { load() }, [status, channel])

  return (
    <>
      <div className="card">
        <div className="card-header">
          <h1 className="card-title">Nhật ký gửi thông báo đa kênh</h1>
          <div className="row" style={{ gap: 8 }}>
            <select style={{ width: 150 }} value={channel} onChange={e => setChannel(e.target.value)}>
              <option value="">— Tất cả kênh —</option>
              {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
            </select>
            <select style={{ width: 160 }} value={status} onChange={e => setStatus(e.target.value)}>
              <option value="">— Tất cả trạng thái —</option>
              {NSTATUS.map((s, i) => <option key={i} value={i}>{s}</option>)}
            </select>
            <button type="button" className="btn ghost sm" onClick={() => api.exportNotificationsXlsx(status === '' ? null : Number(status), channel === '' ? null : Number(channel)).catch(e => alert(e.message))}>
              <Icon name="excel" size={14} /> Xuất Excel (.xlsx)
            </button>
            <button type="button" className="btn ghost sm" onClick={() => api.exportNotificationsPdf(status === '' ? null : Number(status), channel === '' ? null : Number(channel)).catch(e => alert(e.message))}>
              <Icon name="pdf" size={14} /> In / Tải PDF
            </button>
          </div>
        </div>
        <div className="table-wrap">
          <table>
            <thead><tr><th>Kênh</th><th>Đến</th><th>Tiêu đề / Nội dung</th><th>Nhà cung cấp</th><th>Trạng thái</th><th>Thời gian</th><th></th></tr></thead>
            <tbody>
              {rows.map(n => (
                <tr key={n.id} className="clickable" onClick={() => setSelected(n)}>
                  <td><span className="badge primary">{n.channelText}</span></td>
                  <td className="mono">{n.toAddress}</td>
                  <td style={{ maxWidth: 280 }}>{n.subject ? <strong>{n.subject}</strong> : ''} <span className="muted">{n.body?.slice(0, 55)}</span></td>
                  <td className="muted">{n.provider || '—'}{n.retryCount > 0 ? ` (retry ${n.retryCount})` : ''}</td>
                  <td><Badge text={n.statusText} css={n.statusCss} /></td>
                  <td className="muted tnum">{fmtDateTime(n.createdAt)}</td>
                  <td className="right"><span className="row-arrow">›</span></td>
                </tr>
              ))}
              {rows.length === 0 && <tr><td colSpan={7} className="muted" style={{ padding: 20 }}>Chưa có thông báo phù hợp.</td></tr>}
            </tbody>
          </table>
        </div>
      </div>

      {selected && <NotificationDetailDrawer n={selected} onClose={() => setSelected(null)} onChanged={load} />}
    </>
  )
}

function NotificationDetailDrawer({ n, onClose, onChanged }) {
  const [msg, setMsg] = useState(null)
  const logs = parseLogs(n.retryLogsJson)

  const act = async (fn) => {
    try {
      const r = await fn()
      setMsg({ ok: true, text: r.data.msg })
      onChanged()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  return (
    <Drawer title={`Thông báo #${n.id}`} subtitle={`${n.channelText} · ${n.toAddress}`} badge={<Badge text={n.statusText} css={n.statusCss} />} onClose={onClose}
      footer={
        <div className="row" style={{ gap: 8 }}>
          {n.status === 3 && <button type="button" className="btn sm" onClick={() => act(() => api.retry(n.id))}>Gửi lại (Retry)</button>}
          {n.status === 1 && <button type="button" className="btn success sm" onClick={() => act(() => api.delivered(n.id))}>Xác nhận đã nhận</button>}
        </div>
      }>
      <Flash msg={msg} />
      {n.error && <Flash msg={{ ok: false, text: `Lỗi gần nhất: ${n.error}` }} />}

      <div className="dl">
        <div className="dl-item"><span className="k">Kênh gửi</span><span className="v">{n.channelText}</span></div>
        <div className="dl-item"><span className="k">Nhà cung cấp</span><span className="v">{n.provider || '—'} ({n.resultCode || '—'})</span></div>
        <div className="dl-item"><span className="k">Địa chỉ nhận</span><span className="v mono">{n.toAddress}</span></div>
        <div className="dl-item"><span className="k">Số lần thử lại</span><span className="v tnum">{n.retryCount} lần</span></div>
        <div className="dl-item"><span className="k">Thời gian gửi</span><span className="v tnum">{fmtDateTime(n.sentAt)}</span></div>
        <div className="dl-item"><span className="k">Thời gian nhận</span><span className="v tnum">{fmtDateTime(n.deliveredAt)}</span></div>
      </div>

      {n.subject && (
        <>
          <div className="section-h">Tiêu đề</div>
          <div className="card" style={{ background: 'var(--surface-subtle)', padding: '10px 14px', marginBottom: 12 }}><strong>{n.subject}</strong></div>
        </>
      )}

      <div className="section-h">Nội dung thông điệp</div>
      <pre style={{ background: 'var(--surface-subtle)', border: '1px solid var(--border)', borderRadius: 8, padding: 12, whiteSpace: 'pre-wrap', fontFamily: 'inherit', fontSize: 13 }}>{n.body}</pre>

      <div className="section-h">Nhật ký giao nhận & Thử lại ({logs.length})</div>
      <div className="timeline">
        {logs.map((l, i) => (
          <div key={i} className="tl-item">
            <div className="tl-dot" />
            <div className="row" style={{ justifyContent: 'space-between' }}>
              <strong>{l.action} · <span className="mono">{l.status} ({l.code})</span></strong>
              <span className="muted tnum" style={{ fontSize: 11.5 }}>{l.at ? fmtDateTime(l.at) : '—'}</span>
            </div>
            <div className="muted" style={{ fontSize: 12.5 }}>{l.detail}</div>
          </div>
        ))}
        {logs.length === 0 && <div className="muted">Chưa có log chi tiết.</div>}
      </div>
    </Drawer>
  )
}

/* ── 3. Templates & Editor Drawer ──────────────────────────────────────────── */
function Templates() {
  const nav = useNavigate()
  const [rows, setRows] = useState([])
  const [edit, setEdit] = useState(null)
  const load = () => api.templates().then(r => setRows(r.data))
  useEffect(() => { load() }, [])

  return (
    <>
      <div className="card">
        <div className="card-header">
          <h1 className="card-title">Mẫu thông báo ({"{{placeholder}}"})</h1>
          <div className="row" style={{ gap: 8 }}>
            <button type="button" className="btn ghost sm" onClick={() => api.exportTableXlsx({
              title: 'Danh sách Mẫu thông báo',
              sheetName: 'MauThongBao',
              fileName: 'mau-thong-bao.xlsx',
              columns: [
                { header: 'Mã mẫu', key: 'code', width: 20 },
                { header: 'Tên mẫu', key: 'name', width: 30 },
                { header: 'Kênh', key: 'channelText', width: 12 },
                { header: 'Tiêu đề', key: 'subject', width: 32 },
                { header: 'Nội dung', key: 'body', width: 45 },
                { header: 'Kích hoạt', key: 'active', width: 12 }
              ],
              rows
            }).catch(e => alert(e.message))}><Icon name="excel" size={14} /> Xuất Excel (.xlsx)</button>
            <button type="button" className="btn ghost sm" onClick={() => api.exportTablePdf({
              title: 'DANH SÁCH MẪU THÔNG BÁO ĐA KÊNH',
              subtitle: `Tổng ${rows.length} mẫu cấu hình`,
              fileName: 'mau-thong-bao.pdf',
              columns: [
                { header: 'Mã mẫu', key: 'code', width: 16 },
                { header: 'Tên mẫu', key: 'name', width: 24 },
                { header: 'Kênh', key: 'channelText', width: 10 },
                { header: 'Tiêu đề', key: 'subject', width: 24 },
                { header: 'Kích hoạt', key: 'active', width: 10 }
              ],
              rows
            }).catch(e => alert(e.message))}><Icon name="pdf" size={14} /> In / Tải PDF</button>
            <button type="button" className="btn sm" onClick={() => setEdit({ id: 0, code: '', name: '', channel: 0, subject: '', body: '', active: true })}>
              <Icon name="plus" size={14} /> Thêm mẫu mới
            </button>
          </div>
        </div>
        <div className="table-wrap">
          <table>
            <thead><tr><th>Mã mẫu</th><th>Tên mẫu</th><th>Kênh</th><th>Tiêu đề</th><th>Trạng thái</th><th></th></tr></thead>
            <tbody>
              {rows.map(t => (
                <tr key={t.id} className="clickable" onClick={() => setEdit(t)}>
                  <td className="mono" style={{ fontWeight: 600 }}>{t.code}</td>
                  <td><strong>{t.name}</strong></td>
                  <td><span className="badge primary">{t.channelText}</span></td>
                  <td className="muted">{t.subject || '—'}</td>
                  <td>{t.active ? <Badge text="Hoạt động" css="success" /> : <Badge text="Tạm tắt" css="secondary" />}</td>
                  <td className="right"><span className="row-arrow">›</span></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {edit && <TemplateDrawer t={edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load() }} onUse={(code) => { setEdit(null); nav(`/send?tpl=${encodeURIComponent(code)}`) }} />}
    </>
  )
}

function TemplateDrawer({ t, onClose, onSaved, onUse }) {
  const [f, setF] = useState({ ...t })
  const [err, setErr] = useState('')
  const up = (k, v) => setF({ ...f, [k]: v })
  const vars = Array.from(new Set([...(f.subject + ' ' + f.body).matchAll(/\{\{\s*(\w+)\s*\}\}/g)].map(m => m[1])))

  const save = async () => {
    try {
      if (!f.name.trim()) { setErr('Cần nhập tên mẫu.'); return }
      await api.saveTemplate({ ...f, channel: Number(f.channel) })
      onSaved()
    } catch (e) { setErr(e.message) }
  }

  return (
    <Drawer title={f.id ? `Mẫu ${f.code}` : 'Tạo mẫu thông báo mới'} subtitle={f.name || 'Cấu hình nội dung và biến thay thế'} onClose={onClose}
      footer={
        <>
          {f.id > 0 && <button type="button" className="btn ghost sm" onClick={() => onUse(f.code)}>Dùng mẫu này để gửi</button>}
          <button type="button" className="btn sm" onClick={save}>Lưu mẫu thông báo</button>
        </>
      }>
      {err && <Flash msg={{ ok: false, text: err }} />}
      <div className="form-grid" style={{ marginBottom: 12 }}>
        <Field label="Mã mẫu"><input value={f.code} onChange={e => up('code', e.target.value)} placeholder="VD: ORDER_PAID" /></Field>
        <Field label="Tên mẫu *"><input value={f.name} onChange={e => up('name', e.target.value)} /></Field>
        <Field label="Kênh gửi">
          <select value={f.channel} onChange={e => up('channel', e.target.value)}>
            {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
          </select>
        </Field>
      </div>
      <Field label="Tiêu đề (Email / Push / Webhook Event)"><input value={f.subject} onChange={e => up('subject', e.target.value)} /></Field>
      <div style={{ marginTop: 10 }}>
        <Field label="Nội dung (dùng {{ten_bien}})"><textarea rows={5} value={f.body} onChange={e => up('body', e.target.value)} /></Field>
      </div>
      {vars.length > 0 && (
        <div style={{ marginTop: 10 }}>
          <div className="muted" style={{ marginBottom: 4 }}>Biến phát hiện trong mẫu:</div>
          <div className="row" style={{ gap: 6 }}>{vars.map(v => <span key={v} className="badge primary mono">{`{{${v}}}`}</span>)}</div>
        </div>
      )}
      <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 12 }}>
        <input type="checkbox" checked={f.active} onChange={e => up('active', e.target.checked)} />
        <span>Kích hoạt sử dụng mẫu này</span>
      </label>
    </Drawer>
  )
}

/* ── 4. Send: Direct / Template / Batch Audience ───────────────────────────── */
function Send() {
  const [searchParams] = useSearchParams()
  const [tab, setTab] = useState(searchParams.get('mode') === 'batch' ? 'batch' : searchParams.get('tpl') ? 'tpl' : 'direct')
  const [d, setD] = useState({ channel: 0, to: '', subject: '', body: '' })
  const [t, setT] = useState({ code: searchParams.get('tpl') || 'INV_ISSUED', to: '', dataText: '{"name":"Anh Nam","invoiceNo":"1C26TAA-00000002","total":"250.000.000đ","code":"HD2026"}' })
  const [b, setB] = useState({ channel: 0, templateCode: '', recipientsText: 'kh1@congty.vn\nkh2@congty.vn', subject: 'Thông báo hệ thống', body: 'Kính gửi Quý khách hàng, hệ thống đã cập nhật tính năng mới.', dataText: '{}' })
  const [msg, setMsg] = useState(null)

  const sendDirect = async () => {
    try { const r = await api.send({ ...d, channel: Number(d.channel) }); setMsg({ ok: true, text: `Đã gửi thông báo #${r.data.id} (${r.data.status})` }) }
    catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  const sendTpl = async () => {
    try { const data = JSON.parse(t.dataText || '{}'); const r = await api.sendTemplate({ code: t.code, to: t.to, data }); setMsg({ ok: true, text: `Đã gửi theo mẫu #${r.data.id} (${r.data.status})` }) }
    catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  const sendBatch = async () => {
    try {
      const recipients = b.recipientsText.split(/[\n,;]+/).map(x => x.trim()).filter(Boolean)
      const data = JSON.parse(b.dataText || '{}')
      const r = await api.sendBatch({ templateCode: b.templateCode || null, channel: Number(b.channel), recipients, subject: b.subject, body: b.body, data })
      setMsg({ ok: r.data.failed === 0, text: `Hoàn tất batch ${r.data.total} người nhận: ${r.data.sent} thành công, ${r.data.failed} thất bại.` })
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  return (
    <>
      <div className="tabs">
        <button type="button" className={`tab-btn ${tab === 'direct' ? 'active' : ''}`} onClick={() => setTab('direct')}>Gửi trực tiếp / Webhook</button>
        <button type="button" className={`tab-btn ${tab === 'tpl' ? 'active' : ''}`} onClick={() => setTab('tpl')}>Gửi theo mẫu</button>
        <button type="button" className={`tab-btn ${tab === 'batch' ? 'active' : ''}`} onClick={() => setTab('batch')}>Gửi hàng loạt (Audience)</button>
      </div>
      <Flash msg={msg} />

      {tab === 'direct' && (
        <div className="card">
          <div className="card-header"><h1 className="card-title">Gửi thông báo trực tiếp</h1></div>
          <div className="form-grid" style={{ marginBottom: 10 }}>
            <Field label="Kênh gửi">
              <select value={d.channel} onChange={e => setD({ ...d, channel: e.target.value })}>
                {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
              </select>
            </Field>
            <Field label="Người nhận (Email / SĐT / Token / URL Webhook HTTPS) *">
              <input value={d.to} onChange={e => setD({ ...d, to: e.target.value })} placeholder="VD: khachhang@congty.vn hoặc https://hooks.example.com/..." />
            </Field>
          </div>
          <Field label="Tiêu đề"><input value={d.subject} onChange={e => setD({ ...d, subject: e.target.value })} /></Field>
          <div style={{ marginTop: 10 }}><Field label="Nội dung *"><textarea rows={4} value={d.body} onChange={e => setD({ ...d, body: e.target.value })} /></Field></div>
          <div style={{ marginTop: 12 }}><button type="button" className="btn sm" onClick={sendDirect}><Icon name="send" size={14} /> Gửi ngay</button></div>
        </div>
      )}

      {tab === 'tpl' && (
        <div className="card">
          <div className="card-header"><h1 className="card-title">Gửi thông báo theo mẫu ({"{{placeholder}}"})</h1></div>
          <div className="form-grid" style={{ marginBottom: 10 }}>
            <Field label="Mã mẫu *"><input value={t.code} onChange={e => setT({ ...t, code: e.target.value })} /></Field>
            <Field label="Người nhận *"><input value={t.to} onChange={e => setT({ ...t, to: e.target.value })} placeholder="VD: kh@dongdo.vn" /></Field>
          </div>
          <Field label="Dữ liệu biến JSON"><textarea rows={4} value={t.dataText} onChange={e => setT({ ...t, dataText: e.target.value })} /></Field>
          <div style={{ marginTop: 12 }}><button type="button" className="btn sm" onClick={sendTpl}><Icon name="send" size={14} /> Render & Gửi</button></div>
        </div>
      )}

      {tab === 'batch' && (
        <div className="card">
          <div className="card-header"><h1 className="card-title">Gửi hàng loạt theo tệp người nhận (Audience Batch)</h1></div>
          <div className="form-grid" style={{ marginBottom: 10 }}>
            <Field label="Kênh gửi">
              <select value={b.channel} onChange={e => setB({ ...b, channel: e.target.value })}>
                {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
              </select>
            </Field>
            <Field label="Mã mẫu (bỏ trống để gửi trực tiếp)"><input value={b.templateCode} onChange={e => setB({ ...b, templateCode: e.target.value })} /></Field>
          </div>
          <Field label="Danh sách người nhận (mỗi dòng 1 địa chỉ) *"><textarea rows={4} value={b.recipientsText} onChange={e => setB({ ...b, recipientsText: e.target.value })} /></Field>
          <div style={{ marginTop: 10 }}><Field label="Tiêu đề"><input value={b.subject} onChange={e => setB({ ...b, subject: e.target.value })} /></Field></div>
          <div style={{ marginTop: 10 }}><Field label="Nội dung"><textarea rows={3} value={b.body} onChange={e => setB({ ...b, body: e.target.value })} /></Field></div>
          <div style={{ marginTop: 12 }}><button type="button" className="btn sm" onClick={sendBatch}><Icon name="send" size={14} /> Gửi hàng loạt</button></div>
        </div>
      )}
    </>
  )
}

export default function App() {
  return (
    <Routes>
      <Route path="/" element={<Layout />}>
        <Route index element={<Dashboard />} />
        <Route path="notifications" element={<Notifications />} />
        <Route path="templates" element={<Templates />} />
        <Route path="send" element={<Send />} />
      </Route>
    </Routes>
  )
}
