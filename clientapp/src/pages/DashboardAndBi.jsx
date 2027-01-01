import React, { useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api, CHANNELS, fmtDateTime, fmtVnd } from '../api'
import { Badge, Flash, Icon } from '../components/Ui'
import { SuitePendingStage } from '../components/suiteMotion.jsx'
import { useVinaPageExport } from '../vinacore-ui/index.js'
import { VinaScene } from '../scene/VinaScene.jsx'
import { NotificationDetailDrawer } from './NotificationsAndDlq'

const SOURCES = {
  dash: () => api.dashboard(),
  bi: () => api.notifyBi(),
  recent: () => api.notifications({ page: 1, pageSize: 8 }),
  campaigns: () => api.campaigns(),
  providers: () => api.providersHealth()
}
const nf = new Intl.NumberFormat('vi-VN')

// Mỗi khối tự tải và tự báo lỗi, một nguồn hỏng không làm trắng cả trang.
function Block({ of, state, retry, height = 90, children }) {
  const broken = of.filter((k) => state.failed[k])
  if (broken.length) return <p className="tl-failed" role="alert">Không tải được phần này. <button type="button" onClick={() => broken.forEach(retry)}>Thử lại</button></p>
  if (of.some((k) => !state.data[k])) return <div className="notify-block-wait" style={{ height }}><SuitePendingStage compact scene="signal" label="Đang tải số liệu" className="notify-signal-wait" /></div>
  return children()
}

export function Dashboard() {
  const nav = useNavigate()
  const [state, setState] = useState({ data: {}, failed: {} })
  const [selected, setSelected] = useState(null)
  const [stage, setStage] = useState('now')
  const axis = useRef(null)

  useVinaPageExport({
    title: 'Tổng quan thông báo',
    onExportExcel: () => api.exportNotificationsXlsx(),
    onExportPdf: () => api.exportNotificationsPdf()
  }, [])

  const load = (key) => SOURCES[key]()
    .then((r) => setState((s) => ({ data: { ...s.data, [key]: r.data }, failed: { ...s.failed, [key]: false } })))
    .catch(() => setState((s) => ({ ...s, failed: { ...s.failed, [key]: true } })))
  const loadAll = () => Promise.all(Object.keys(SOURCES).map(load))
  useEffect(() => {
    loadAll()
    window.addEventListener('mininotify-refresh', loadAll)
    return () => window.removeEventListener('mininotify-refresh', loadAll)
  }, [])

  // Mốc nào chạm giữa màn hình thì cảnh biển đổi theo mốc đó.
  useEffect(() => {
    const io = new IntersectionObserver((list) => { const on = list.find((x) => x.isIntersecting); if (on) setStage(on.target.dataset.mark) }, { rootMargin: '-38% 0px -58% 0px' })
    axis.current.querySelectorAll('[data-mark]').forEach((el) => io.observe(el))
    return () => io.disconnect()
  }, [])

  const { dash, bi, recent, campaigns, providers } = state.data
  const channels = useMemo(() => (bi?.byChannel || []).filter((c) => c.total > 0), [bi])
  const scene = useMemo(() => ({ stage, rows: channels.map((c) => ({ value: c.total, bad: c.dlq > 0 })) }), [channels, stage])
  const campaignList = campaigns?.items || campaigns || []
  const todos = dash && campaigns && providers ? [
    { n: dash.dlqActiveCount, text: 'tin gửi lỗi chờ xử lý', to: '/dlq' },
    { n: (providers.items || providers).filter((p) => p.circuitState === 'Open').length, text: 'nhà cung cấp đang bị ngắt', to: '/providers' },
    { n: campaignList.filter((c) => c.status === 'Draft').length, text: 'chiến dịch còn là bản nháp', to: '/campaigns' },
    { n: campaignList.filter((c) => c.status === 'Scheduled').length, text: 'chiến dịch đã hẹn giờ', to: '/campaigns' }
  ].filter((t) => t.n > 0) : []
  const days = dash?.days || []
  const top = Math.max(1, ...days.map((d) => d.ok + d.failed))
  const weekTotal = days.reduce((n, d) => n + d.ok + d.failed, 0)
  const rows = recent?.items || recent || []

  return (
    <div className="tl" data-dash="dong-thoi-gian">
      <div className="tl-sky">
        <VinaScene
          className="tl-scene"
          label="Lưu lượng từng kênh gửi tin"
          load={() => import('../scene/lighthouse.js')}
          data={scene}
          items={channels.map((c) => ({ label: c.channel, note: `${nf.format(c.total)} tin${c.failed ? `, ${c.failed} lỗi` : ''}` }))}
          onPick={(i) => { const c = CHANNELS.indexOf(channels[i]?.channel); nav(c >= 0 ? `/notifications?channel=${c}` : '/notifications') }}
        />
        {bi && channels.length === 0 && <p className="tl-empty">Chưa có tin nào được gửi, nên chưa có phao kênh nào trên biển.</p>}
      </div>

      <ol className="tl-axis" ref={axis}>
        <li className="tl-mark tl-now" data-mark="now">
          <h1>Tin gửi thành công</h1>
          <Block of={['dash']} state={state} retry={load} height={150}>
            {() => (
              <>
                <p className="tl-hero">{nf.format(dash.sent + dash.delivered)}</p>
                <p>{dash.total ? `Trên ${nf.format(dash.total)} tin đã phát, tổng cước ${fmtVnd(dash.totalCostVnd)}.` : 'Chưa có tin nào được phát.'}</p>
                {dash.simulated > 0 && <p>{`Trong đó ${nf.format(dash.simulated)} tin mới lưu trong hệ thống, vì kênh chưa nối nhà cung cấp.`}</p>}
              </>
            )}
          </Block>
          <div className="tl-actions">
            <button type="button" className="btn" onClick={() => nav('/send')}>Gửi thông báo</button>
            <button type="button" className="tl-link" onClick={() => nav('/campaigns')}>Mở chiến dịch</button>
          </div>
        </li>

        <li className="tl-mark" data-mark="todo">
          <h2>Cần xử lý hôm nay</h2>
          <Block of={['dash', 'campaigns', 'providers']} state={state} retry={load}>
            {() => todos.length === 0 ? <p>Không còn việc nào đang chờ.</p> : (
              <ul className="tl-todo">
                {todos.map((t) => <li key={t.text}><button type="button" onClick={() => nav(t.to)}><strong>{t.n}</strong><span>{t.text}</span></button></li>)}
              </ul>
            )}
          </Block>
        </li>

        <li className="tl-mark" data-mark="week">
          <h2>Bảy ngày qua</h2>
          <Block of={['dash']} state={state} retry={load} height={200}>
            {() => weekTotal === 0 ? <p>Bảy ngày qua chưa có tin nào.</p> : (
              <>
                <p>{`${nf.format(weekTotal)} tin, ${nf.format(days.reduce((n, d) => n + d.failed, 0))} tin lỗi.`}</p>
                <div className="tl-chart" role="img" aria-label={days.map((d) => `${d.day.slice(8)}/${d.day.slice(5, 7)}: ${d.ok} gửi được, ${d.failed} lỗi`).join('; ')}>
                  {days.map((d) => (
                    <div key={d.day} tabIndex={0} data-tip={`${d.ok} gửi được, ${d.failed} lỗi`}>
                      <b>{d.ok + d.failed || ''}</b>
                      <span className="bad" style={{ height: `${(d.failed / top) * 120}px` }} />
                      <span style={{ height: `${(d.ok / top) * 120}px` }} />
                      <small>{`${d.day.slice(8)}/${d.day.slice(5, 7)}`}</small>
                    </div>
                  ))}
                </div>
                <p className="tl-legend"><i /> Gửi được <i className="bad" /> Lỗi</p>
              </>
            )}
          </Block>
        </li>

        <li className="tl-mark" data-mark="recent">
          <h2>Tin vừa gửi</h2>
          <Block of={['recent']} state={state} retry={load} height={320}>
            {() => rows.length === 0 ? <p>Chưa có tin nào.</p> : (
              <ul className="tl-list">
                {rows.map((n) => (
                  <li key={n.id} className={n.status === 3 ? 'bad' : ''}>
                    <button type="button" onClick={() => setSelected(n)}>
                      <time>{fmtDateTime(n.createdAt)}</time>
                      <strong>{n.subject || n.body}</strong>
                      <span>{`${n.channelText} tới ${n.toAddress}. ${n.statusText}.`}</span>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </Block>
          <button type="button" className="tl-link" onClick={() => nav('/notifications')}>Xem toàn bộ nhật ký</button>
        </li>
      </ol>

      {selected && <NotificationDetailDrawer n={rows.find((x) => x.id === selected.id) || selected} onClose={() => setSelected(null)} onChanged={loadAll} />}
    </div>
  )
}

export function BiReports() {
  const [bi, setBi] = useState(null)
  const [err, setErr] = useState('')

  useVinaPageExport({
    title: 'Báo cáo Tỷ lệ Giao nhận & Chi phí Viễn thông BI',
    onExportExcel: () => api.exportBiXlsx(),
    onExportPdf: () => api.exportBiPdf()
  }, [])

  useEffect(() => {
    api.notifyBi().then(r => setBi(r.data)).catch(e => setErr(e.message))
  }, [])

  if (err) return <Flash msg={{ ok: false, text: err }} />
  if (!bi) return <SuitePendingStage scene="signal" label="Đang tổng hợp báo cáo Delivery & Cost BI…" className="notify-pending" />

  const maxCost = Math.max(1, ...bi.byChannel.map(c => Number(c.totalCostVnd || 0)))

  return (
    <>
      <div className="card">
        <div className="card-header">
          <div>
            <h1 className="card-title">Báo cáo Tỷ lệ Giao nhận & Chi phí Viễn thông BI</h1>
            <div className="muted">So sánh hiệu suất SMS / Zalo ZNS vs Email, tỷ lệ cứu vãn Auto-Fallback, mã lỗi & DLQ</div>
          </div>
        </div>

        <div className="kpi-grid" style={{ marginBottom: 0 }}>
          <div className="kpi">
            <div className="kpi-top"><span className="kpi-label">Tỷ lệ tiếp nhận (Acceptance)</span><div className="kpi-icon"><Icon name="check" size={16} /></div></div>
            <div className="kpi-val" style={{ color: 'var(--ok)' }}>{bi.acceptanceRatePct}%</div>
            <div className="kpi-sub"><span>Xác nhận Delivered: {bi.confirmedDeliveryRatePct}% ({bi.delivered}/{bi.total})</span></div>
          </div>
          <div className="kpi">
            <div className="kpi-top"><span className="kpi-label">Hiệu quả Auto-Fallback</span><div className="kpi-icon"><Icon name="route" size={16} /></div></div>
            <div className="kpi-val" style={{ color: 'var(--brand)' }}>{bi.fallbackRescueRatePct}%</div>
            <div className="kpi-sub"><span>Cứu vãn {bi.fallbackDeliveredCount}/{bi.fallbackCount} tin fallback</span></div>
          </div>
          <div className="kpi">
            <div className="kpi-top"><span className="kpi-label">Chi phí / Tin giao thành công</span><div className="kpi-icon"><Icon name="bar" size={16} /></div></div>
            <div className="kpi-val" style={{ fontSize: 19 }}>{fmtVnd(bi.overallCostPerDeliveredVnd ?? bi.avgCostVnd)} <span className="muted" style={{ fontSize: 12 }}>({fmtVnd(bi.totalCostVnd)})</span></div>
            <div className="kpi-sub"><span>Tiết kiệm ZNS vs SMS: {fmtVnd(bi.znsSavingsVnd)}</span></div>
          </div>
          <div className="kpi">
            <div className="kpi-top"><span className="kpi-label">Tồn đọng Dead-Letter (DLQ)</span><div className="kpi-icon"><Icon name="dlq" size={16} /></div></div>
            <div className="kpi-val" style={{ color: bi.dlqActiveCount > 0 ? 'var(--err)' : 'var(--ok)' }}>{bi.dlqActiveCount}</div>
            <div className="kpi-sub"><span>Đã xử lý đóng: {bi.dlqResolvedCount}</span></div>
          </div>
        </div>
      </div>

      <div className="charts-grid">
        <div className="card">
          <div className="card-header"><h2 className="card-title">Cơ cấu chi phí SMS/ZNS vs Email</h2></div>
          <svg viewBox="0 0 460 155" style={{ width: '100%', height: 160 }} role="img" aria-label="Chi phí theo kênh">
            {bi.byChannel.map((x, i) => {
              const y = 10 + i * 28
              const w = Math.max(8, (Number(x.totalCostVnd) / maxCost) * 230)
              return (
                <g key={x.channel}>
                  <text x="4" y={y + 14} fontSize="12" fill="#475569" fontWeight="600">{x.channel}</text>
                  <rect x="92" y={y + 3} width="230" height="15" rx="5" fill="#f1f5f9" />
                  <rect x="92" y={y + 3} width={w} height="15" rx="5" fill={x.channel === 'SMS' ? '#d97706' : x.channel === 'Zalo' ? '#0f766e' : '#0284c7'} />
                  <text x="334" y={y + 14} fontSize="11.5" fill="#0f172a" fontWeight="700">{fmtVnd(x.totalCostVnd)}</text>
                </g>
              )
            })}
          </svg>
          <div className="dl" style={{ marginTop: 10, marginBottom: 0 }}>
            <div className="dl-item"><span className="k">Nhóm SMS & Zalo ZNS</span><span className="v tnum">{bi.smsZnsCount} tin · {fmtVnd(bi.smsZnsCostVnd)}</span></div>
            <div className="dl-item"><span className="k">Nhóm Email / Push / Hook</span><span className="v tnum">{bi.emailOtherCount} tin · {fmtVnd(bi.emailOtherCostVnd)}</span></div>
          </div>
        </div>

        <div className="card">
          <div className="card-header"><h2 className="card-title">Phân tích mã lỗi & Bounce</h2><span className="pill">{bi.errorReasons.length} loại lỗi</span></div>
          <div className="table-wrap">
            <table>
              <colgroup>
                <col style={{ width: 78 }} />
                <col style={{ width: 65 }} />
                <col />
                <col style={{ width: 65 }} />
              </colgroup>
              <thead><tr><th>Kênh</th><th>Mã</th><th>Nguyên nhân lỗi</th><th className="right">SL</th></tr></thead>
              <tbody>
                {bi.errorReasons.map((e, i) => (
                  <tr key={i}>
                    <td><span className="badge secondary">{e.channel}</span></td>
                    <td className="mono">{e.code}</td>
                    <td><span className="cell-ellipsis" title={e.reason}>{e.reason}</span></td>
                    <td className="right tnum"><strong>{e.count}</strong></td>
                  </tr>
                ))}
                {bi.errorReasons.length === 0 && <tr><td colSpan={4} className="muted">Không có lỗi phát sinh.</td></tr>}
              </tbody>
            </table>
          </div>
        </div>
      </div>

      <div className="card">
        <div className="card-header"><h2 className="card-title">Hiệu suất chi tiết theo từng kênh gửi</h2></div>
        <div className="table-wrap">
          <table>
            <colgroup>
              <col style={{ width: 100 }} />
              <col style={{ width: 78 }} />
              <col style={{ width: 72 }} />
              <col style={{ width: 85 }} />
              <col style={{ width: 72 }} />
              <col style={{ width: 70 }} />
              <col style={{ width: 95 }} />
              <col style={{ width: 90 }} />
              <col style={{ width: 115 }} />
              <col style={{ width: 105 }} />
            </colgroup>
            <thead>
              <tr>
                <th>Kênh</th><th className="right">Tổng</th><th className="right">Đã gửi</th><th className="right">Đã nhận</th>
                <th className="right">Thất bại</th><th className="right">DLQ</th><th className="right">Đạt (%)</th>
                <th className="right">Segments</th><th className="right">Tổng cước</th><th className="right">Cước/Tin đạt</th>
              </tr>
            </thead>
            <tbody>
              {bi.byChannel.map(c => (
                <tr key={c.channel}>
                  <td><span className="badge primary">{c.channel}</span></td>
                  <td className="right tnum"><strong>{c.total}</strong></td>
                  <td className="right tnum">{c.sent}</td>
                  <td className="right tnum" style={{ color: 'var(--ok)', fontWeight: 700 }}>{c.delivered}</td>
                  <td className="right tnum" style={{ color: 'var(--err)' }}>{c.failed}</td>
                  <td className="right tnum">{c.dlq}</td>
                  <td className="right tnum"><span className="badge success">{c.deliveryRatePct}%</span></td>
                  <td className="right tnum">{c.totalSegments}</td>
                  <td className="right tnum"><strong>{fmtVnd(c.totalCostVnd)}</strong></td>
                  <td className="right tnum" style={{ color: 'var(--brand)', fontWeight: 700 }}>{fmtVnd(c.costPerDeliveredVnd ?? c.avgCostVnd)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      <div className="card">
        <div className="card-header"><h2 className="card-title">Top Mẫu thông báo theo sản lượng</h2></div>
        <div className="table-wrap">
          <table>
            <colgroup>
              <col style={{ width: 170 }} />
              <col />
              <col style={{ width: 90 }} />
              <col style={{ width: 85 }} />
              <col style={{ width: 95 }} />
              <col style={{ width: 85 }} />
              <col style={{ width: 120 }} />
            </colgroup>
            <thead>
              <tr><th>Mã mẫu</th><th>Tên mẫu</th><th>Kênh</th><th className="right">Sản lượng</th><th className="right">Đạt (%)</th><th className="right">Lỗi</th><th className="right">Chi phí</th></tr>
            </thead>
            <tbody>
              {bi.topTemplates.map(t => (
                <tr key={t.code}>
                  <td className="mono">{t.code}</td>
                  <td><span className="cell-ellipsis" title={t.name}><strong>{t.name}</strong></span></td>
                  <td><span className="badge primary">{t.channel}</span></td>
                  <td className="right tnum">{t.volume}</td>
                  <td className="right tnum"><span className="badge success">{t.deliveryRatePct}%</span></td>
                  <td className="right tnum">{t.failed}</td>
                  <td className="right tnum"><strong>{fmtVnd(t.totalCostVnd)}</strong></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {(bi.providerSlaRows?.length > 0 || bi.campaignSummary) && (
        <div className="charts-grid">
          <div className="card">
            <div className="card-header"><h2 className="card-title">Sức khỏe Mục tiêu phản hồi Nhà cung cấp & Ngắt kết nối tự động</h2></div>
            <div className="table-wrap">
              <table>
                <thead><tr><th>Nhà cung cấp</th><th>Kênh</th><th>Ngắt kết nối</th><th className="right">Độ trễ / Mục tiêu phản hồi</th><th className="right">Thành công</th></tr></thead>
                <tbody>
                  {(bi.providerSlaRows || []).map(p => (
                    <tr key={p.providerCode}>
                      <td className="mono" style={{ fontWeight: 700 }}>{p.providerCode}</td>
                      <td><span className="badge primary">{p.channel}</span></td>
                      <td><Badge text={p.circuitState} css={p.circuitState === 'Closed' ? 'success' : p.circuitState === 'HalfOpen' ? 'warning' : 'danger'} /></td>
                      <td className="right tnum">{p.avgLatencyMs} / {p.slaTargetMs} ms</td>
                      <td className="right tnum">{p.successRatePct}%</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card">
            <div className="card-header"><h2 className="card-title">Hiệu quả Chiến dịch & A/B Uplift BI</h2></div>
            <div className="dl" style={{ marginBottom: 0 }}>
              <div className="dl-item"><span className="k">Chiến dịch đã chạy / Lên lịch</span><span className="v tnum">{bi.campaignSummary?.completedCampaigns ?? 0} hoàn tất · {bi.campaignSummary?.scheduledCampaigns ?? 0} chờ chạy</span></div>
              <div className="dl-item"><span className="k">Tổng phát Chiến dịch</span><span className="v tnum">{bi.campaignSummary?.totalSent ?? 0} tin ({fmtVnd(bi.campaignSummary?.totalCampaignCostVnd)})</span></div>
              <div className="dl-item"><span className="k">A/B Test CTR Uplift TB</span><span className="v tnum" style={{ color: 'var(--ok)' }}>+{bi.abUpliftSummary?.avgUpliftPct ?? 0}%</span></div>
              <div className="dl-item"><span className="k">Mẫu thắng cuộc tiêu biểu</span><span className="v mono">{bi.abUpliftSummary?.topWinnerTemplate || '—'}</span></div>
            </div>
          </div>
        </div>
      )}
    </>
  )
}
