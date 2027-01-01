import React, { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { SuitePendingStage } from '../components/suiteMotion.jsx'
import { useLocation, useSearchParams } from 'react-router-dom'
import { api, CHANNELS, NSTATUS, fmtDateTime, fmtVnd, parseLogs } from '../api'
import { Badge, Drawer, Field, Flash, Icon, Modal, Pager } from '../components/Ui'
import { useVinaPageExport } from '../vinacore-ui/index.js'


const OUTBOX_MUTATIONS = { delete: 'Xóa nhật ký', retry: 'Gửi lại', delivered: 'Đánh dấu đã nhận (thủ công)' }
function notificationId(id) { return Number.isInteger(id) && id > 0 && id <= 2147483647 }
function outboxChannel(value) { return typeof value === 'string' && /^[0-4]$/.test(value) ? value : '' }

function outboxStatus(n) {
  if (String(n.resultCode || '').toUpperCase() === 'SIM') return { text: 'Chỉ lưu, chưa gửi', css: 'warning' }
  if (n.status === 2) return { text: 'Đã ghi nhận nhận', css: 'success' }
  if (n.status === 1) return { text: 'Đã ghi nhận gửi', css: 'info' }
  if (n.status === 0) return { text: 'Chờ gửi', css: 'secondary' }
  if (n.status === 3) return { text: 'Thất bại', css: 'danger' }
  return { text: 'Chưa xác định', css: 'secondary' }
}

function outboxEligible(row, action) {
  if (!notificationId(row?.id)) return false
  if (action === 'delete') return true
  if (action === 'retry') return row.status === 3
  if (action === 'delivered') return row.status === 1 && String(row.resultCode || '').toUpperCase() !== 'SIM'
  return false
}

// Native NotifyService.Paginate clamps the page. Status/channel/provider are exact native filters.
function outboxPage(data, request) {
  if (!Array.isArray(data?.items) || !Number.isInteger(data.totalCount) || data.totalCount < 0 || data.totalCount > 500 ||
      ![15, 25, 50].includes(data.pageSize) || data.pageSize !== request.pageSize ||
      data.totalPages !== Math.max(1, Math.ceil(data.totalCount / data.pageSize)) ||
      data.page !== Math.min(request.page, data.totalPages) ||
      data.items.length !== Math.min(data.pageSize, Math.max(0, data.totalCount - (data.page - 1) * data.pageSize))) {
    throw new Error('Phản hồi phân trang không khớp yêu cầu.')
  }
  const ids = new Set()
  for (const row of data.items) {
    if (!notificationId(row?.id) || ids.has(row.id) ||
        (request.status !== null && row.status !== request.status) ||
        (request.channel !== null && row.channel !== request.channel) ||
        (request.provider && (typeof row.provider !== 'string' || row.provider.toLowerCase() !== request.provider.toLowerCase()))) {
      throw new Error('Bản ghi trả về không khớp bộ lọc hoặc mã duy nhất.')
    }
    ids.add(row.id)
  }
  return data
}

function outboxConfirmation(row, action) {
  if (!outboxEligible(row, action)) return null
  if (action === 'delete') return 'Xóa bản ghi thông báo #' + row.id + '?'
  if (action === 'retry') return 'Gửi lại thông báo thất bại #' + row.id + '? Có thể phát sinh một lần gửi đến người nhận.'
  return 'Đánh dấu thủ công thông báo #' + row.id + ' là đã nhận? Chỉ xác nhận khi đã kiểm tra với người nhận. Đây không phải chứng nhận của nhà cung cấp.'
}

function outboxNativeAction(row, action, source = api) {
  const opts = { confirmed: true }
  if (action === 'delete') return source.deleteNotification(row.id, opts)
  if (action === 'retry') return source.retry(row.id, opts)
  if (action === 'delivered') return source.delivered(row.id, opts)
  throw new Error('Thao tác không hợp lệ.')
}

const OUTBOX_CSS = `
.notify-outbox { min-width:0; }
.notify-outbox .card { min-width:0; }
.notify-outbox .outbox-head { display:flex; align-items:flex-start; justify-content:space-between; gap:12px; flex-wrap:wrap; border-bottom:1px solid var(--border); margin-bottom:14px; padding-bottom:10px; }
.notify-outbox .outbox-note { font-size:12px; color:var(--text-secondary); margin:4px 0 12px; line-height:1.55; }
.notify-outbox .filter-bar { display:grid; grid-template-columns:minmax(200px,2fr) repeat(3,minmax(120px,1fr)); gap:10px; }
.notify-outbox .filter-bar .f-item { min-width:0 !important; max-width:none !important; }
.notify-outbox .filter-bar input,.notify-outbox .filter-bar select { width:100%; min-height:45px; }
.notify-outbox .pager select,.notify-outbox .btn,.notify-outbox-detail .btn { min-height:45px; min-width:45px; }
.notify-outbox .table-wrap { min-width:0; overflow:auto; max-width:100%; }
.notify-outbox table { min-width:1080px; }
.notify-outbox .outbox-state { padding:20px 14px; min-height:84px; }
.notify-outbox tr:focus-visible,.notify-outbox .btn:focus-visible,.notify-outbox-detail .btn:focus-visible { outline:2px solid var(--brand); outline-offset:-2px; }
.notify-outbox tr[data-selected=true] td { background:var(--brand-soft); }
.notify-outbox-detail .drawer-panel { max-width:100vw; }
.notify-outbox-detail .drawer-foot .row { flex-wrap:wrap; }
@media(max-width:820px){.notify-outbox .filter-bar { grid-template-columns:repeat(2,minmax(0,1fr)); }}
@media(max-width:480px){.notify-outbox .filter-bar { grid-template-columns:minmax(0,1fr); }}
@media(prefers-reduced-motion:reduce){.notify-outbox .btn,.notify-outbox-detail .btn,.notify-outbox-detail .drawer-panel { transition:none!important; animation:none!important; }}
`

export function NotificationDetailDrawer({ n, onClose, onChanged, workspace = null }) {
  const [msg, setMsg] = useState(null)
  const parsedLogs = parseLogs(n.retryLogsJson)
  const logs = workspace && !Array.isArray(parsedLogs) ? [] : parsedLogs
  const drawerRef = useRef(null)
  const recorded = workspace ? outboxStatus(n) : { text: n.statusText, css: n.statusCss }
  useLayoutEffect(() => { if (workspace) drawerRef.current?.querySelector('.drawer-head button')?.focus() }, [Boolean(workspace), n.id])

  const act = async (fn, closeOnSuccess = false) => {
    try {
      const r = await fn()
      setMsg({ ok: true, text: r.data?.msg || 'Thao tác thành công.' })
      await onChanged()
      if (closeOnSuccess) onClose()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const content = (
    <Drawer title={`Thông báo #${n.id}`} subtitle={`${n.channelText} · ${n.toAddress}`} badge={<Badge text={recorded.text} css={recorded.css} />} onClose={onClose}
      footer={
        <div className="row" style={{ gap: 8, width: '100%', justifyContent: 'space-between' }}>
          <button type="button" className="btn danger sm" disabled={workspace ? workspace.busy || workspace.held : undefined} onClick={() => { if (workspace) workspace.perform('delete', n.id); else if (confirm(`Xóa bản ghi thông báo #${n.id}?`)) act(() => api.deleteNotification(n.id), true) }}>
            <Icon name="trash" size={14} /> Xóa nhật ký
          </button>
          <div className="row" style={{ gap: 8 }}>
            {n.status === 3 && <button type="button" className="btn sm" disabled={workspace ? workspace.busy || workspace.held : undefined} onClick={() => workspace ? workspace.perform('retry', n.id) : act(() => api.retry(n.id))}><Icon name="refresh" size={14} /> Gửi lại</button>}
            {(workspace ? outboxEligible(n, 'delivered') : n.status === 1 && n.resultCode !== 'SIM') && <button type="button" className="btn success sm" disabled={workspace ? workspace.busy || workspace.held : undefined} onClick={() => workspace ? workspace.perform('delivered', n.id) : act(() => api.delivered(n.id))}><Icon name="check" size={14} /> {workspace ? 'Đánh dấu đã nhận (thủ công)' : 'Xác nhận đã nhận'}</button>}
          </div>
        </div>
      }>
      <Flash msg={msg} />
      {workspace && <p className="muted">Trạng thái và thời điểm ghi nhận trong hệ thống; không phải bằng chứng độc lập từ nhà cung cấp. {workspace.held ? 'Kết quả thao tác chưa rõ; không gửi lại trong phiên hiện tại.' : ''}</p>}
      {n.error && <Flash msg={{ ok: false, text: `Lỗi gần nhất: ${n.error}` }} />}

      <div className="dl">
        <div className="dl-item"><span className="k">Kênh gửi</span><span className="v">{n.channelText}{n.fallbackUsed ? ` (Fallback từ ${n.fallbackFromChannelText})` : ''}</span></div>
        <div className="dl-item"><span className="k">Nhà cung cấp</span><span className="v">{n.provider || '—'} ({n.resultCode || '—'})</span></div>
        <div className="dl-item"><span className="k">Địa chỉ nhận</span><span className="v mono">{n.toAddress}</span></div>
        <div className="dl-item"><span className="k">Segments & Cước</span><span className="v tnum">{workspace ? (n.segmentsCount ?? '—') : (n.segmentsCount || 1)} seg · {workspace && n.unitCostVnd == null ? '—' : fmtVnd(n.unitCostVnd)}</span></div>
        <div className="dl-item"><span className="k">Số lần thử lại</span><span className="v tnum">{n.retryCount} / {workspace ? (n.maxRetries ?? '—') : (n.maxRetries ?? 3)} lần</span></div>
        <div className="dl-item"><span className="k">{workspace ? 'Thời điểm ghi nhận gửi' : 'Thời gian gửi'}</span><span className="v tnum">{fmtDateTime(n.sentAt)}</span></div>
        <div className="dl-item"><span className="k">{workspace ? 'Thời điểm ghi nhận nhận' : 'Thời gian nhận'}</span><span className="v tnum">{fmtDateTime(n.deliveredAt)}</span></div>
        <div className="dl-item"><span className="k">Dead-Letter Queue</span><span className="v">{n.isDeadLetter ? 'Đang nằm trong DLQ' : n.dlqResolved ? 'Đã xử lý DLQ' : 'Không'}</span></div>
      </div>

      {n.subject && (
        <>
          <div className="section-h">Tiêu đề</div>
          <div className="card" style={{ background: 'var(--surface-subtle)', padding: '10px 14px', marginBottom: 12 }}><strong>{n.subject}</strong></div>
        </>
      )}

      <div className="section-h">Nội dung thông điệp</div>
      <pre style={{ background: 'var(--surface-subtle)', border: '1px solid var(--border)', borderRadius: 8, padding: 12, whiteSpace: 'pre-wrap', wordBreak: 'break-word', fontFamily: 'inherit', fontSize: 13 }}>{n.body}</pre>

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
  return workspace ? <div className="notify-outbox-detail" ref={drawerRef}>{content}</div> : content
}

export function Notifications() {
  const loc = useLocation()
  const [sp] = useSearchParams()
  const urlChannel = outboxChannel(sp.get('channel'))
  const [status, setStatus] = useState('')
  const [channelState, setChannelState] = useState(() => ({ url: urlChannel, value: urlChannel }))
  const channel = channelState.url === urlChannel ? channelState.value : urlChannel
  const [provider, setProvider] = useState('')
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [snapshot, setSnapshot] = useState(null)
  const [selectedId, setSelectedId] = useState(null)
  const [msg, setMsg] = useState(null)
  const [readError, setReadError] = useState('')
  const [working, setWorking] = useState(false)
  const mounted = useRef(false)
  const epoch = useRef(0)
  const dataRef = useRef(null)
  const selectedRef = useRef(null)
  const selectionEpoch = useRef(0)
  const awaitingRead = useRef(new Set())
  const actionLock = useRef(null)
  const heldRows = useRef(new Set())
  const focusRef = useRef(null)
  const currentScope = useRef('')
  const locationOwner = loc.pathname + loc.search + loc.hash
  const scope = JSON.stringify([loc.key, locationOwner, status, channel, provider, q, page, pageSize])
  currentScope.current = scope

  useLayoutEffect(() => {
    mounted.current = true
    return () => { mounted.current = false; epoch.current++; selectionEpoch.current++; dataRef.current = null; selectedRef.current = null }
  }, [])
  useLayoutEffect(() => {
    if (channelState.url !== urlChannel) {
      setChannelState({ url: urlChannel, value: urlChannel })
      setPage(1)
    }
  }, [urlChannel, channelState.url])

  const live = useCallback(() => mounted.current && currentScope.current === scope &&
    window.location.pathname + window.location.search + window.location.hash === locationOwner &&
    /^\/notifications\/?$/i.test(window.location.pathname), [scope, locationOwner])

  const invalidate = useCallback(() => {
    const n = ++epoch.current
    dataRef.current = null
    selectedRef.current = null
    selectionEpoch.current++
    focusRef.current = null
    setSelectedId(null)
    setSnapshot(null)
    setReadError('')
    return n
  }, [])

  const load = useCallback(async () => {
    if (!live() || document.visibilityState === 'hidden') return
    const n = invalidate()
    const refreshed = [...awaitingRead.current]
    const request = { status: status === '' ? null : Number(status), channel: channel === '' ? null : Number(channel),
      provider: provider || null, q: q.trim() || null, page, pageSize }
    try {
      const response = await api.notifications(request, { cache: 'no-store' })
      if (!live() || n !== epoch.current) return
      const data = outboxPage(response.data, request)
      const accepted = { scope, epoch: n, data }
      dataRef.current = accepted
      refreshed.forEach(id => awaitingRead.current.delete(id))
      setSnapshot(accepted)
    } catch (e) {
      if (live() && n === epoch.current) setReadError({ scope, text: 'Không nhận được dữ liệu khớp bộ lọc. Hãy đọc lại hoặc kiểm tra phiên.' })
    }
  }, [live, invalidate, scope, status, channel, provider, q, page, pageSize])
  useEffect(() => { load() }, [load])
  useEffect(() => {
    const reread = () => { invalidate(); if (live()) load() }
    const onVisibility = () => { if (document.visibilityState === 'hidden') invalidate(); else reread() }
    const onPageShow = e => { if (e.persisted) reread() }
    const events = ['mininotify-refresh', 'storage', 'vinacore:rbac-updated', 'vinacore:auth-updated', 'vc-rbac-sync']
    events.forEach(name => window.addEventListener(name, reread))
    window.addEventListener('pagehide', invalidate)
    window.addEventListener('pageshow', onPageShow)
    document.addEventListener('visibilitychange', onVisibility)
    return () => {
      events.forEach(name => window.removeEventListener(name, reread))
      window.removeEventListener('pagehide', invalidate)
      window.removeEventListener('pageshow', onPageShow)
      document.removeEventListener('visibilitychange', onVisibility)
    }
  }, [live, load, invalidate])

  const owned = snapshot && snapshot.scope === scope && snapshot.epoch === epoch.current && dataRef.current === snapshot
  const paged = owned ? snapshot.data : null
  const currentReadError = readError?.scope === scope ? readError.text : ''
  const ready = () => !!(live() && document.visibilityState !== 'hidden' && owned && dataRef.current === snapshot && epoch.current === snapshot.epoch)
  const selected = paged?.items.find(x => x.id === selectedId) || null
  const change = fn => { invalidate(); setMsg(null); fn() }
  const close = () => {
    selectedRef.current = null
    selectionEpoch.current++
    setSelectedId(null)
    const target = focusRef.current
    focusRef.current = null
    if (target?.isConnected) target.focus()
  }
  const choose = (id, target) => {
    if (!ready() || !notificationId(id) || !paged.items.some(x => x.id === id)) return
    selectedRef.current = id
    selectionEpoch.current++
    focusRef.current = target || null
    setSelectedId(id)
  }

  const exportAllowed = !!paged && !q.trim() && !provider && !working && awaitingRead.current.size === 0
  const exportCurrent = () => ready() && !q.trim() && !provider && !actionLock.current && awaitingRead.current.size === 0
  const exportOutbox = format => {
    if (!exportCurrent()) throw new Error('Bộ lọc hoặc dữ liệu đã thay đổi; không xuất danh sách cũ.')
    const args = [status === '' ? null : Number(status), channel === '' ? null : Number(channel), { isCurrent: exportCurrent }]
    return format === 'xlsx' ? api.exportNotificationsXlsx(...args) : api.exportNotificationsPdf(...args)
  }
  useVinaPageExport(exportAllowed ? {
    screenKey: 'notify-outbox:' + scope,
    title: 'Nhật ký theo trạng thái/kênh của tổ chức đang hoạt động',
    onExportExcel: () => exportOutbox('xlsx'),
    onExportPdf: () => exportOutbox('pdf')
  } : null)

  const rowHeld = id => heldRows.current.has(id) || awaitingRead.current.has(id)
  const perform = async (action, id, requireSelected = true) => {
    if (!ready() || actionLock.current || rowHeld(id) || (requireSelected && selectedRef.current !== id)) return
    const row = paged.items.find(x => x.id === id)
    const ask = outboxConfirmation(row, action)
    const selectedGeneration = selectionEpoch.current
    if (!ask || !window.confirm(ask)) return
    if (!ready() || actionLock.current || rowHeld(id) || selectionEpoch.current !== selectedGeneration || (requireSelected && selectedRef.current !== id)) return
    const ticket = { id, action, scope, epoch: snapshot.epoch, selection: selectedGeneration }
    const currentActionOwner = () => ready() && selectionEpoch.current === ticket.selection
    actionLock.current = ticket
    setWorking(true)
    setMsg(null)
    try {
      const result = await outboxNativeAction(row, action)
      if (result?.data?.ok !== true) throw new Error('Chưa xác minh được phản hồi.')
      awaitingRead.current.add(id)
      if (currentActionOwner()) setMsg({ ok: true, text: OUTBOX_MUTATIONS[action] + ' #' + id + ': máy chủ ghi nhận thành công. Đang đọc lại trạng thái.' })
    } catch {
      // No automatic re-send. A refreshed unchanged Failed row does not unlock an uncertain retry.
      heldRows.current.add(id)
      if (currentActionOwner()) setMsg({ ok: false, text: 'Chưa xác minh kết quả thao tác #' + id + '. Không thử lại trong phiên này; kiểm tra bản ghi và nhà cung cấp trước.' })
    } finally {
      if (actionLock.current === ticket) {
        actionLock.current = null
        if (mounted.current) setWorking(false)
      }
      if (currentActionOwner()) await load()
    }
  }
  return (
    <div className="notify-outbox">
      <style>{OUTBOX_CSS}</style>
      <Flash msg={msg} />
      <div className="card">
        <div className="card-header outbox-head">
          <div><span className="muted">VẬN HÀNH · OUTBOX</span><h1 className="card-title">Nhật ký gửi thông báo đa kênh</h1><p className="outbox-note">Trạng thái ghi nhận trong hệ thống, không phải bằng chứng độc lập của bên nhận. Tìm trong tối đa 500 bản ghi gần nhất theo trạng thái/kênh.</p></div>
          <button type="button" className="btn ghost" onClick={() => { setMsg(null); load() }} disabled={working}><Icon name="refresh" size={14} /> Đọc lại</button>
        </div>

        <div className="filter-bar">
          <div className="f-item" style={{ minWidth: 220 }}>
            <label htmlFor="outbox-q">Tìm người nhận / Nội dung / Lỗi</label>
            <input id="outbox-q" placeholder="SĐT, Email, nội dung hoặc mã lỗi..." value={q} onChange={e => { const v = e.target.value; change(() => { setQ(v); setPage(1) }) }} />
          </div>
          <div className="f-item" style={{ maxWidth: 160 }}>
            <label htmlFor="outbox-channel">Kênh gửi</label>
            <select id="outbox-channel" value={channel} onChange={e => { const v = e.target.value; change(() => { setChannelState({ url: urlChannel, value: v }); setPage(1) }) }}>
              <option value="">— Tất cả kênh —</option>
              {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
            </select>
          </div>
          <div className="f-item" style={{ maxWidth: 165 }}>
            <label htmlFor="outbox-status">Trạng thái ghi nhận</label>
            <select id="outbox-status" value={status} onChange={e => { const v = e.target.value; change(() => { setStatus(v); setPage(1) }) }}>
              <option value="">— Tất cả —</option>
              {NSTATUS.map((s, i) => <option key={i} value={i}>{i === 1 ? 'Gửi / chỉ lưu (hệ thống)' : i === 2 ? 'Đã ghi nhận nhận' : s}</option>)}
            </select>
          </div>
          <div className="f-item" style={{ maxWidth: 160 }}>
            <label htmlFor="outbox-provider">Nhà cung cấp</label>
            <select id="outbox-provider" value={provider} onChange={e => { const v = e.target.value; change(() => { setProvider(v); setPage(1) }) }}>
              <option value="">— Tất cả NCC —</option>
              <option value="ZaloOA">ZaloOA</option>
              <option value="SMSBrand">SMSBrand</option>
              <option value="SMTP">SMTP</option>
              <option value="FCM">FCM</option>
              <option value="WebhookHTTP">WebhookHTTP</option>
            </select>
          </div>
        </div>

        <div className="table-wrap" data-no-row-detail="true" aria-busy={!paged && !currentReadError}>
          <table>
            <colgroup>
              <col style={{ width: 88 }} />
              <col style={{ width: 205 }} />
              <col style={{ width: 245 }} />
              <col style={{ width: 135 }} />
              <col style={{ width: 105 }} />
              <col style={{ width: 92 }} />
              <col style={{ width: 150 }} />
              <col style={{ width: 160 }} />
            </colgroup>
            <thead>
              <tr>
                <th>Kênh</th><th>Đến</th><th>Tiêu đề / Nội dung</th><th>Nhà cung cấp</th>
                <th>Trạng thái</th><th className="right">Cước</th><th>Thời gian</th><th></th>
              </tr>
            </thead>
            <tbody>
              {paged?.items.map(n => (
                <tr key={n.id} data-no-row-detail="true" data-selected={selectedId === n.id} className="clickable" tabIndex={0} aria-label={'Xem thông báo #' + n.id} onClick={e => choose(n.id, e.currentTarget)} onKeyDown={e => { if (e.target === e.currentTarget && ['Enter', ' '].includes(e.key)) { e.preventDefault(); choose(n.id, e.currentTarget) } }}>
                  <td>
                    <span className="badge primary">{n.channelText}</span>
                    {n.fallbackUsed && <span className="badge warning" style={{ marginLeft: 4 }}>FB</span>}
                  </td>
                  <td><span className="cell-ellipsis mono" title={n.toAddress}>{n.toAddress}</span></td>
                  <td>
                    <span className="cell-ellipsis" title={`${n.subject || ''} ${n.body || ''}`}>
                      {n.subject ? <strong>{n.subject} </strong> : null}
                      <span className="muted">{n.body}</span>
                    </span>
                  </td>
                  <td className="muted">
                    <span className="cell-ellipsis">{n.provider || '—'}{n.retryCount > 0 ? ` (retry ${n.retryCount})` : ''}</span>
                  </td>
                  <td><Badge {...outboxStatus(n)} />{rowHeld(n.id) && <span className="muted" style={{ display: 'block' }}>Chờ đối chiếu</span>}</td>
                  <td className="right tnum">{n.unitCostVnd == null ? '—' : fmtVnd(n.unitCostVnd)}</td>
                  <td className="muted tnum">{fmtDateTime(n.createdAt)}</td>
                  <td className="right">
                    <div className="row" style={{ flexWrap:'nowrap', gap:5, justifyContent:'flex-end' }}>
                      <button type="button" className="btn ghost sm" aria-label={'Chi tiết thông báo #' + n.id} onClick={e => { e.stopPropagation(); choose(n.id, e.currentTarget) }}>Xem #{n.id}</button>
                      <button type="button" className="btn gray sm" aria-label={'Xóa thông báo #' + n.id} disabled={working || rowHeld(n.id)} onClick={e => { e.stopPropagation(); perform('delete', n.id, false) }}><Icon name="trash" size={14} /></button>
                    </div>
                  </td>
                </tr>
              ))}
              {!paged && <tr><td colSpan={8} className="outbox-state" role="status">{currentReadError ? <><strong>Không tải được nhật ký.</strong><p>{currentReadError}</p><button type="button" className="btn ghost" onClick={load}>Thử lại</button></> : <SuitePendingStage compact announce={false} scene="signal" label="Đang đọc nhật ký theo bộ lọc…" className="notify-pending" />}</td></tr>}
              {paged && paged.items.length === 0 && <tr><td colSpan={8} className="outbox-state" role="status">Chưa có thông báo phù hợp trong phạm vi dữ liệu đã đọc.</td></tr>}
            </tbody>
          </table>
        </div>

        {paged && <Pager page={paged.page} pageSize={paged.pageSize} totalCount={paged.totalCount} totalPages={paged.totalPages} onPage={v => change(() => setPage(v))} onPageSize={v => change(() => { setPageSize(v); setPage(1) })} />}
        <p className="outbox-note" role="status">{q.trim() || provider ? 'Không xuất tệp khi đang lọc tìm kiếm hoặc nhà cung cấp: máy chủ chỉ hỗ trợ trạng thái và kênh.' : awaitingRead.current.size > 0 ? 'Có thao tác chưa được đọc lại; hãy đọc lại nhật ký trước khi xuất.' : 'Xuất theo trạng thái/kênh của tổ chức đang hoạt động, không phải bản sao chính xác danh sách đang xem. Excel tối đa 5.000 nhật ký và danh mục mẫu tin, PDF tối đa 300 nhật ký.'}</p>
      </div>

      {selected && <NotificationDetailDrawer key={selected.id} n={selected} onClose={close} onChanged={load} workspace={{ perform, busy: working, held: rowHeld(selected.id) }} />}
    </div>
  )
}

export function DlqWorkbench() {
  const [sp, setSp] = useSearchParams()
  const [tab, setTabState] = useState(sp.get('tab') === 'reconcile' ? 'reconcile' : 'dlq')
  const setTab = (next) => {
    setTabState(next)
    setSp({ tab: next }, { replace: true })
  }
  useEffect(() => {
    const t = sp.get('tab')
    if (t === 'dlq' || t === 'reconcile') setTabState(t)
  }, [sp])
  const [paged, setPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [bi, setBi] = useState(null)
  const [channel, setChannel] = useState('')
  const [q, setQ] = useState('')
  const [includeResolved, setIncludeResolved] = useState(false)
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [checkedIds, setCheckedIds] = useState([])
  const [inspectItem, setInspectItem] = useState(null)
  const [editForm, setEditForm] = useState(null)
  const [msg, setMsg] = useState(null)

  const load = async () => {
    try {
      const [r, rbi] = await Promise.all([
        api.dlq({
          channel: channel === '' ? null : Number(channel),
          q: q.trim() || null,
          includeResolved,
          page,
          pageSize
        }),
        api.notifyBi().catch(() => ({ data: null }))
      ])
      setPaged(r.data)
      if (rbi.data) setBi(rbi.data)
      setCheckedIds([])
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  useEffect(() => { load() }, [channel, q, includeResolved, page, pageSize])

  useVinaPageExport({
    title: tab === 'reconcile'
      ? 'Đối soát Cước Viễn thông & Bù trừ DLQ'
      : 'Hàng đợi Lỗi Dead-Letter Queue (DLQ)',
    onExportExcel: () => {
      if (tab === 'reconcile') {
        const chRows = bi?.byChannel || []
        return api.exportTableXlsx({
          title: 'Đối soát Cước Viễn thông & Bù trừ Tin lỗi DLQ',
          sheetName: 'DoiSoatCuocDLQ',
          fileName: 'doi-soat-cuoc-dlq.xlsx',
          columns: [
            { header: 'Kênh / Nhà mạng', key: 'channel', width: 18 },
            { header: 'Tổng gửi', key: 'total', width: 12 },
            { header: 'Đã giao', key: 'delivered', width: 12 },
            { header: 'Thất bại', key: 'failed', width: 12 },
            { header: 'DLQ tồn', key: 'dlq', width: 12 },
            { header: 'Segments', key: 'totalSegments', width: 14 },
            { header: 'Cước/Tin đạt (VNĐ)', key: 'costPerDeliveredVnd', width: 18 },
            { header: 'Tổng cước (VNĐ)', key: 'totalCostVnd', width: 18 }
          ],
          rows: chRows
        })
      }
      return api.exportTableXlsx({
        title: 'Danh sách Dead-Letter Queue (DLQ)',
        sheetName: 'DLQ',
        fileName: 'dlq-queue.xlsx',
        columns: [
          { header: 'ID', key: 'id', width: 10 },
          { header: 'Kênh', key: 'channelText', width: 12 },
          { header: 'Người nhận', key: 'toAddress', width: 28 },
          { header: 'Mã lỗi', key: 'resultCode', width: 12 },
          { header: 'Lý do DLQ', key: 'dlqReason', width: 40 },
          { header: 'Retry', key: 'retryCount', width: 10 },
          { header: 'Đã xử lý', key: 'dlqResolved', width: 12 }
        ],
        rows: paged.items || []
      })
    },
    onExportPdf: () => {
      if (tab === 'reconcile') {
        const chRows = bi?.byChannel || []
        return api.exportTablePdf({
          title: 'ĐỐI SOÁT CƯỚC VIỄN THÔNG & BÙ TRỪ DLQ',
          subtitle: `Tổng cước: ${fmtVnd(bi?.totalCostVnd)} · Tiết kiệm ZNS: ${fmtVnd(bi?.znsSavingsVnd)}`,
          fileName: 'doi-soat-cuoc-dlq.pdf',
          columns: [
            { header: 'Kênh', key: 'channel', width: 14 },
            { header: 'Tổng gửi', key: 'total', width: 10 },
            { header: 'Đã giao', key: 'delivered', width: 10 },
            { header: 'DLQ', key: 'dlq', width: 8 },
            { header: 'Segments', key: 'totalSegments', width: 10 },
            { header: 'Tổng cước (đ)', key: 'totalCostVnd', width: 18 }
          ],
          rows: chRows
        })
      }
      return api.exportTablePdf({
        title: 'BÁO CÁO HÀNG ĐỢI LỖI DEAD-LETTER QUEUE (DLQ)',
        subtitle: `Tổng ${paged.totalCount} bản ghi DLQ`,
        fileName: 'dlq-queue.pdf',
        columns: [
          { header: 'ID', key: 'id', width: 8 },
          { header: 'Kênh', key: 'channelText', width: 10 },
          { header: 'Người nhận', key: 'toAddress', width: 22 },
          { header: 'Mã', key: 'resultCode', width: 10 },
          { header: 'Lý do DLQ', key: 'dlqReason', width: 32 }
        ],
        rows: paged.items || []
      })
    }
  }, [tab, paged.items, paged.totalCount, bi])

  const openEditor = (n) => {
    setInspectItem(n)
    setEditForm({ channel: n.channel, toAddress: n.toAddress, subject: n.subject || '', body: n.body || '', resolveNote: 'Đã kiểm tra & xử lý thủ công' })
  }

  const toggleCheck = (id) => setCheckedIds(prev => prev.includes(id) ? prev.filter(x => x !== id) : [...prev, id])
  const toggleAll = () => {
    const visibleIds = (paged.items || []).filter(x => !x.dlqResolved).map(x => x.id)
    setCheckedIds(checkedIds.length === visibleIds.length && visibleIds.length > 0 ? [] : visibleIds)
  }

  const bulkRetry = async () => {
    if (checkedIds.length === 0) return
    try {
      const r = await api.bulkRetryDlq(checkedIds)
      setMsg({ ok: r.data.failed === 0, text: `Gửi lại ${r.data.total} tin lỗi: ${r.data.succeeded} thành công, ${r.data.failed} vẫn lỗi.` })
      load()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const requeueOne = async () => {
    try {
      const r = await api.requeueDlq(inspectItem.id, {
        channel: Number(editForm.channel),
        toAddress: editForm.toAddress,
        subject: editForm.subject,
        body: editForm.body
      })
      setMsg({ ok: true, text: r.data.msg })
      setInspectItem(null)
      load()
    } catch (e) { setMsg({ ok: false, text: e.message }); load() }
  }

  const resolveOne = async (id, note) => {
    try {
      const r = await api.resolveDlq(id, note)
      setMsg({ ok: true, text: r.data.msg })
      setInspectItem(null)
      load()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  return (
    <>
      <Flash msg={msg} />
      <div className="tabs">
        <button type="button" className={`tab-btn ${tab === 'dlq' ? 'active' : ''}`} onClick={() => setTab('dlq')}>
          Hàng đợi Lỗi Dead-Letter (DLQ · {paged.totalCount})
        </button>
        <button type="button" className={`tab-btn ${tab === 'reconcile' ? 'active' : ''}`} onClick={() => setTab('reconcile')}>
          Đối soát Cước Viễn thông &amp; Bù trừ DLQ (Kế toán)
        </button>
      </div>

      {tab === 'reconcile' ? (
        <div className="card">
          <div className="card-header">
            <div>
              <h1 className="card-title">Đối soát Cước Nhà mạng &amp; Bù trừ Tin lỗi DLQ (ZNS / SMS / Email)</h1>
              <div className="muted">Tổng hợp sản lượng tính cước thực tế, đối chiếu số segment SMS/ZNS, chi phí thất bại DLQ và mức tiết kiệm từ Auto-Fallback</div>
            </div>
          </div>

          {bi ? (
            <>
              <div className="kpi-grid">
                <div className="kpi">
                  <div className="kpi-label">Tổng Cước Phát sinh Kỳ này</div>
                  <div className="kpi-val">{fmtVnd(bi.totalCostVnd)}</div>
                  <div className="kpi-sub"><span>{bi.total} bản tin trên {bi.byChannel?.length || 0} kênh</span></div>
                </div>
                <div className="kpi">
                  <div className="kpi-label">Tiết kiệm Nhờ Định tuyến ZNS</div>
                  <div className="kpi-val" style={{ color: 'var(--ok)' }}>{fmtVnd(bi.znsSavingsVnd)}</div>
                  <div className="kpi-sub"><span>Cứu vãn Auto-Fallback: {bi.fallbackRescueRatePct}%</span></div>
                </div>
                <div className="kpi">
                  <div className="kpi-label">Tin lỗi DLQ (Chờ khấu trừ/Retry)</div>
                  <div className="kpi-val" style={{ color: bi.dlqActiveCount > 0 ? 'var(--err)' : 'var(--ok)' }}>{bi.dlqActiveCount}</div>
                  <div className="kpi-sub"><span>Đã đối soát đóng: {bi.dlqResolvedCount}</span></div>
                </div>
              </div>

              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Kênh / Nhà mạng</th><th className="right">Tổng gửi</th><th className="right">Đã giao</th>
                      <th className="right">Thất bại / DLQ</th><th className="right">Segments</th>
                      <th className="right">Đơn giá TB/tin</th><th className="right">Tổng cước đối soát</th>
                    </tr>
                  </thead>
                  <tbody>
                    {(bi.byChannel || []).map(c => (
                      <tr key={c.channel}>
                        <td><span className="badge primary">{c.channel}</span></td>
                        <td className="right tnum">{c.total}</td>
                        <td className="right tnum" style={{ color: 'var(--ok)', fontWeight: 700 }}>{c.delivered}</td>
                        <td className="right tnum" style={{ color: c.dlq > 0 ? 'var(--err)' : 'var(--muted)' }}>{c.failed} ({c.dlq} DLQ)</td>
                        <td className="right tnum">{c.totalSegments}</td>
                        <td className="right tnum">{fmtVnd(c.costPerDeliveredVnd ?? c.avgCostVnd)}</td>
                        <td className="right tnum"><strong>{fmtVnd(c.totalCostVnd)}</strong></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          ) : (
            <div className="muted">Đang tải số liệu đối soát cước…</div>
          )}
        </div>
      ) : (
      <>
      <div className="card">
        <div className="card-header">
          <div>
            <h1 className="card-title">Dead-Letter Queue (DLQ) &amp; Xử lý Thất bại Vĩnh viễn</h1>
            <div className="muted">Thanh lọc tin lỗi vượt ngưỡng retry (-124 Zalo, 550 Hard Bounce, 410 FCM, 504 Timeout), sửa payload &amp; Requeue hàng loạt</div>
          </div>
          <div className="row" style={{ gap: 8 }}>
            <button type="button" className="btn sm" disabled={checkedIds.length === 0} onClick={bulkRetry}>
              <Icon name="refresh" size={14} /> Gửi lại đã chọn ({checkedIds.length})
            </button>
          </div>
        </div>

        <div className="filter-bar">
          <div className="f-item" style={{ minWidth: 220 }}>
            <label>Tìm kiếm trong DLQ</label>
            <input placeholder="Địa chỉ nhận, lý do lỗi, payload..." value={q} onChange={e => { setQ(e.target.value); setPage(1) }} />
          </div>
          <div className="f-item" style={{ maxWidth: 165 }}>
            <label>Kênh</label>
            <select value={channel} onChange={e => { setChannel(e.target.value); setPage(1) }}>
              <option value="">— Tất cả kênh —</option>
              {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
            </select>
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: 6, marginBottom: 6, cursor: 'pointer' }}>
            <input type="checkbox" checked={includeResolved} onChange={e => { setIncludeResolved(e.target.checked); setPage(1) }} />
            <span>Hiện cả bản ghi đã xử lý/đóng</span>
          </label>
        </div>

        <div className="table-wrap">
          <table>
            <colgroup>
              <col style={{ width: 36 }} />
              <col style={{ width: 85 }} />
              <col style={{ width: 195 }} />
              <col style={{ width: 230 }} />
              <col style={{ width: 225 }} />
              <col style={{ width: 95 }} />
              <col style={{ width: 170 }} />
            </colgroup>
            <thead>
              <tr>
                <th><input type="checkbox" aria-label="Chọn tất cả" onChange={toggleAll} checked={checkedIds.length > 0 && checkedIds.length === (paged.items || []).filter(x => !x.dlqResolved).length} /></th>
                <th>Kênh</th><th>Người nhận</th><th>Nội dung / Payload</th><th>Lý do vào DLQ</th><th>Trạng thái</th><th className="right">Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {(paged.items || []).map(n => (
                <tr key={n.id}>
                  <td>
                    {!n.dlqResolved && <input type="checkbox" checked={checkedIds.includes(n.id)} onChange={() => toggleCheck(n.id)} />}
                  </td>
                  <td><span className="badge primary">{n.channelText}</span></td>
                  <td><span className="cell-ellipsis mono" title={n.toAddress}>{n.toAddress}</span></td>
                  <td><span className="cell-ellipsis" title={n.body}>{n.body}</span></td>
                  <td><span className="cell-ellipsis" style={{ color: 'var(--err)' }} title={n.dlqReason || n.error}>{n.resultCode ? `[${n.resultCode}] ` : ''}{n.dlqReason || n.error || 'Lỗi gửi'}</span></td>
                  <td>{n.dlqResolved ? <Badge text="Đã xử lý" css="success" /> : <Badge text={`DLQ (${n.retryCount}x)`} css="danger" />}</td>
                  <td className="right">
                    <div className="row" style={{ justifyContent: 'flex-end', gap: 5 }}>
                      <button type="button" className="btn ghost xs" onClick={() => openEditor(n)}>Sửa và gửi lại</button>
                      {!n.dlqResolved && <button type="button" className="btn gray xs" onClick={() => resolveOne(n.id, 'Đóng từ danh sách DLQ')}>Đóng</button>}
                    </div>
                  </td>
                </tr>
              ))}
              {(paged.items || []).length === 0 && <tr><td colSpan={7} className="muted" style={{ padding: 20 }}>Hàng đợi Dead-Letter Queue đang sạch!</td></tr>}
            </tbody>
          </table>
        </div>

        <Pager page={paged.page} pageSize={paged.pageSize} totalCount={paged.totalCount} totalPages={paged.totalPages} onPage={setPage} onPageSize={s => { setPageSize(s); setPage(1) }} />
      </div>
      </>
      )}

      {inspectItem && editForm && (
        <Modal wide title={`Sửa Payload & Requeue DLQ #${inspectItem.id}`} onClose={() => setInspectItem(null)}
          footer={
            <>
              <button type="button" className="btn gray sm" onClick={() => resolveOne(inspectItem.id, editForm.resolveNote)}>Đánh dấu Đã xử lý (Discard)</button>
              <button type="button" className="btn sm" onClick={requeueOne}><Icon name="refresh" size={14} /> Lưu sửa & Gửi lại ngay</button>
            </>
          }>
          <Flash msg={{ ok: false, text: `Lỗi gốc (${inspectItem.resultCode || 'ERR'}): ${inspectItem.dlqReason || inspectItem.error}` }} />
          <div className="form-grid" style={{ marginBottom: 12 }}>
            <Field label="Chuyển sang Kênh khác">
              <select value={editForm.channel} onChange={e => setEditForm({ ...editForm, channel: e.target.value })}>
                {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
              </select>
            </Field>
            <Field label="Địa chỉ nhận đã sửa (SĐT / Email / URL) *">
              <input className="mono" value={editForm.toAddress} onChange={e => setEditForm({ ...editForm, toAddress: e.target.value })} />
            </Field>
          </div>
          <Field label="Tiêu đề">
            <input value={editForm.subject} onChange={e => setEditForm({ ...editForm, subject: e.target.value })} />
          </Field>
          <div style={{ marginTop: 10 }}>
            <Field label="Nội dung / Payload JSON">
              <textarea rows={5} className="mono" value={editForm.body} onChange={e => setEditForm({ ...editForm, body: e.target.value })} />
            </Field>
          </div>
          <div style={{ marginTop: 10 }}>
            <Field label="Ghi chú nếu đánh dấu đóng/bỏ qua">
              <input value={editForm.resolveNote} onChange={e => setEditForm({ ...editForm, resolveNote: e.target.value })} />
            </Field>
          </div>
        </Modal>
      )}
    </>
  )
}
