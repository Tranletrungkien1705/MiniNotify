import React, { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api, CHANNELS, NSTATUS, fmtDateTime, fmtVnd, parseLogs } from '../api'
import { Badge, Drawer, Field, Flash, Icon, Modal, Pager } from '../components/Ui'
import { useVinaPageExport } from '../vinacore-ui/index.js'

export function NotificationDetailDrawer({ n, onClose, onChanged }) {
  const [msg, setMsg] = useState(null)
  const logs = parseLogs(n.retryLogsJson)

  const act = async (fn, closeOnSuccess = false) => {
    try {
      const r = await fn()
      setMsg({ ok: true, text: r.data?.msg || 'Thao tác thành công.' })
      await onChanged()
      if (closeOnSuccess) onClose()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  return (
    <Drawer title={`Thông báo #${n.id}`} subtitle={`${n.channelText} · ${n.toAddress}`} badge={<Badge text={n.statusText} css={n.statusCss} />} onClose={onClose}
      footer={
        <div className="row" style={{ gap: 8, width: '100%', justifyContent: 'space-between' }}>
          <button type="button" className="btn danger sm" onClick={() => { if (confirm(`Xóa bản ghi thông báo #${n.id}?`)) act(() => api.deleteNotification(n.id), true) }}>
            <Icon name="trash" size={14} /> Xóa nhật ký
          </button>
          <div className="row" style={{ gap: 8 }}>
            {n.status === 3 && <button type="button" className="btn sm" onClick={() => act(() => api.retry(n.id))}><Icon name="refresh" size={14} /> Gửi lại</button>}
            {n.status === 1 && n.resultCode !== 'SIM' && <button type="button" className="btn success sm" onClick={() => act(() => api.delivered(n.id))}><Icon name="check" size={14} /> Xác nhận đã nhận</button>}
          </div>
        </div>
      }>
      <Flash msg={msg} />
      {n.error && <Flash msg={{ ok: false, text: `Lỗi gần nhất: ${n.error}` }} />}

      <div className="dl">
        <div className="dl-item"><span className="k">Kênh gửi</span><span className="v">{n.channelText}{n.fallbackUsed ? ` (Fallback từ ${n.fallbackFromChannelText})` : ''}</span></div>
        <div className="dl-item"><span className="k">Nhà cung cấp</span><span className="v">{n.provider || '—'} ({n.resultCode || '—'})</span></div>
        <div className="dl-item"><span className="k">Địa chỉ nhận</span><span className="v mono">{n.toAddress}</span></div>
        <div className="dl-item"><span className="k">Segments & Cước</span><span className="v tnum">{n.segmentsCount || 1} seg · {fmtVnd(n.unitCostVnd)}</span></div>
        <div className="dl-item"><span className="k">Số lần thử lại</span><span className="v tnum">{n.retryCount} / {n.maxRetries ?? 3} lần</span></div>
        <div className="dl-item"><span className="k">Thời gian gửi</span><span className="v tnum">{fmtDateTime(n.sentAt)}</span></div>
        <div className="dl-item"><span className="k">Thời gian nhận</span><span className="v tnum">{fmtDateTime(n.deliveredAt)}</span></div>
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
}

export function Notifications() {
  const [paged, setPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [sp] = useSearchParams()
  const [status, setStatus] = useState('')
  const [channel, setChannel] = useState(CHANNELS[sp.get('channel')] ? sp.get('channel') : '')
  const [provider, setProvider] = useState('')
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [selected, setSelected] = useState(null)
  const [msg, setMsg] = useState(null)

  const load = async () => {
    try {
      const r = await api.notifications({
        status: status === '' ? null : Number(status),
        channel: channel === '' ? null : Number(channel),
        provider: provider || null,
        q: q.trim() || null,
        page,
        pageSize
      })
      setPaged(r.data)
      if (selected) {
        const u = (r.data.items || []).find(x => x.id === selected.id)
        if (u) setSelected(u)
      }
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  useEffect(() => { load() }, [status, channel, provider, q, page, pageSize])

  useVinaPageExport({
    title: 'Nhật ký Hàng đợi Outbox đa kênh',
    onExportExcel: () => api.exportNotificationsXlsx(status === '' ? null : Number(status), channel === '' ? null : Number(channel)),
    onExportPdf: () => api.exportNotificationsPdf(status === '' ? null : Number(status), channel === '' ? null : Number(channel))
  }, [status, channel])

  const remove = async (e, id) => {
    e.stopPropagation()
    if (!confirm(`Xóa bản ghi thông báo #${id}?`)) return
    try {
      const r = await api.deleteNotification(id)
      setMsg({ ok: true, text: r.data.msg })
      load()
    } catch (ex) { setMsg({ ok: false, text: ex.message }) }
  }

  return (
    <>
      <Flash msg={msg} />
      <div className="card">
        <div className="card-header">
          <h1 className="card-title">Nhật ký gửi thông báo đa kênh</h1>
        </div>

        <div className="filter-bar">
          <div className="f-item" style={{ minWidth: 220 }}>
            <label>Tìm người nhận / Nội dung / Lỗi</label>
            <input placeholder="SĐT, Email, nội dung hoặc mã lỗi..." value={q} onChange={e => { setQ(e.target.value); setPage(1) }} />
          </div>
          <div className="f-item" style={{ maxWidth: 160 }}>
            <label>Kênh gửi</label>
            <select value={channel} onChange={e => { setChannel(e.target.value); setPage(1) }}>
              <option value="">— Tất cả kênh —</option>
              {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
            </select>
          </div>
          <div className="f-item" style={{ maxWidth: 165 }}>
            <label>Trạng thái</label>
            <select value={status} onChange={e => { setStatus(e.target.value); setPage(1) }}>
              <option value="">— Tất cả —</option>
              {NSTATUS.map((s, i) => <option key={i} value={i}>{s}</option>)}
            </select>
          </div>
          <div className="f-item" style={{ maxWidth: 160 }}>
            <label>Nhà cung cấp</label>
            <select value={provider} onChange={e => { setProvider(e.target.value); setPage(1) }}>
              <option value="">— Tất cả NCC —</option>
              <option value="ZaloOA">ZaloOA</option>
              <option value="SMSBrand">SMSBrand</option>
              <option value="SMTP">SMTP</option>
              <option value="FCM">FCM</option>
              <option value="WebhookHTTP">WebhookHTTP</option>
            </select>
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <colgroup>
              <col style={{ width: 88 }} />
              <col style={{ width: 205 }} />
              <col style={{ width: 245 }} />
              <col style={{ width: 135 }} />
              <col style={{ width: 105 }} />
              <col style={{ width: 92 }} />
              <col style={{ width: 150 }} />
              <col style={{ width: 52 }} />
            </colgroup>
            <thead>
              <tr>
                <th>Kênh</th><th>Đến</th><th>Tiêu đề / Nội dung</th><th>Nhà cung cấp</th>
                <th>Trạng thái</th><th className="right">Cước</th><th>Thời gian</th><th></th>
              </tr>
            </thead>
            <tbody>
              {(paged.items || []).map(n => (
                <tr key={n.id} className="clickable" onClick={() => setSelected(n)}>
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
                  <td><Badge text={n.statusText} css={n.statusCss} /></td>
                  <td className="right tnum">{fmtVnd(n.unitCostVnd)}</td>
                  <td className="muted tnum">{fmtDateTime(n.createdAt)}</td>
                  <td className="right">
                    <button type="button" className="btn gray xs" title="Xóa" onClick={e => remove(e, n.id)}><Icon name="trash" size={12} /></button>
                  </td>
                </tr>
              ))}
              {(paged.items || []).length === 0 && <tr><td colSpan={8} className="muted" style={{ padding: 20 }}>Chưa có thông báo phù hợp.</td></tr>}
            </tbody>
          </table>
        </div>

        <Pager page={paged.page} pageSize={paged.pageSize} totalCount={paged.totalCount} totalPages={paged.totalPages} onPage={setPage} onPageSize={s => { setPageSize(s); setPage(1) }} />
      </div>

      {selected && <NotificationDetailDrawer n={selected} onClose={() => setSelected(null)} onChanged={load} />}
    </>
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
