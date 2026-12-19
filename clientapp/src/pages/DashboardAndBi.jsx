import React, { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { api, fmtDateTime, fmtVnd } from '../api'
import { Badge, Flash, Icon } from '../components/Ui'
import { VinaWorkflowMap, useVinaPageExport } from '../vinacore-ui/index.js'
import { NotificationDetailDrawer } from './NotificationsAndDlq'

export function Dashboard() {
  const nav = useNavigate()
  const [d, setD] = useState(null)
  const [rows, setRows] = useState([])
  const [meta, setMeta] = useState({ providers: [], templates: 0, abTests: 0, campaigns: 0, orgs: 1 })
  const [selected, setSelected] = useState(null)
  const [err, setErr] = useState('')

  useVinaPageExport({
    title: 'Tổng quan Luồng Omnichannel',
    onExportExcel: () => api.exportNotificationsXlsx(),
    onExportPdf: () => api.exportNotificationsPdf()
  }, [])

  const load = async () => {
    try {
      const [rd, rn, rp, rt, rab, rc, ro] = await Promise.all([
        api.dashboard(),
        api.notifications({ page: 1, pageSize: 15 }),
        api.providersHealth().catch(() => ({ data: [] })),
        api.templates({ page: 1, pageSize: 1 }).catch(() => ({ data: { totalCount: 0 } })),
        api.abTests({ page: 1, pageSize: 1 }).catch(() => ({ data: { totalCount: 0 } })),
        api.campaigns({ page: 1, pageSize: 1 }).catch(() => ({ data: { totalCount: 0 } })),
        api.orgs({ page: 1, pageSize: 1 }).catch(() => ({ data: { totalCount: 1 } }))
      ])
      setD(rd.data)
      const nextRows = rn.data?.items || rn.data || []
      setRows(nextRows)
      setSelected(prev => prev ? (nextRows.find(x => x.id === prev.id) || prev) : null)
      const tList = rt.data?.items || rt.data || []
      const abList = rab.data?.items || rab.data || []
      const cList = rc.data?.items || rc.data || []
      const oList = ro.data?.items || ro.data || []
      setMeta({
        providers: rp.data || [],
        templates: rt.data?.totalCount ?? tList.length,
        abTests: rab.data?.totalCount ?? abList.length,
        campaigns: rc.data?.totalCount ?? cList.length,
        orgs: ro.data?.totalCount ?? oList.length
      })
    } catch (e) { setErr(e.message) }
  }
  useEffect(() => {
    load()
    const onRefresh = () => load()
    window.addEventListener('mininotify-refresh', onRefresh)
    return () => window.removeEventListener('mininotify-refresh', onRefresh)
  }, [])

  if (err) return <Flash msg={{ ok: false, text: err }} />
  if (!d) return <div className="card muted">Đang tải tổng quan thông báo…</div>

  const maxChan = Math.max(1, ...(d.byChannel || []).map(x => x.count))
  const maxStat = Math.max(1, d.sent, d.delivered, d.failed)
  const openCircuits = meta.providers.filter(p => p.circuitState === 'Open').length
  const deliveryRate = d.total ? Math.round(((d.delivered + d.sent) / d.total) * 100) : 0

  const workflowSteps = [
    {
      id: 'b1', stepNo: 1, phase: 'input',
      title: 'Tổ chức & Nhà cung cấp ZNS/SMS/Email',
      subtitle: 'Cấu hình khóa kết nối & cam kết chất lượng ZaloOA, SMSBrand, SMTP, FCM',
      role: 'Quản trị',
      count: `${meta.orgs} org · ${meta.providers.length} NCC`,
      status: 'ok',
      to: '/providers?tab=orgs'
    },
    {
      id: 'b2', stepNo: 2, phase: 'input',
      title: 'Soạn Mẫu Tin & Bảng giá Nhà mạng',
      subtitle: 'Soạn biến {{code}}, đếm Segment SMS & bảng giá ZNS/SMS',
      role: 'Marketing',
      count: meta.templates,
      countLabel: 'mẫu tin',
      status: 'ok',
      to: '/templates?tab=pricing'
    },
    {
      id: 'b3', stepNo: 3, phase: 'approve',
      title: 'Duyệt Mẫu 4 mắt & Thử nghiệm A/B',
      subtitle: 'Kiểm duyệt 4 mắt trước publish & đo CTR Uplift mẫu A/B',
      role: 'Kiểm soát',
      count: meta.abTests,
      countLabel: 'A/B test',
      status: 'ok',
      to: '/ab-tests?tab=approval',
      passLabel: 'Bước 4 · Đẩy Chiến dịch',
      passRoute: '/campaigns',
      failLabel: 'Chỉnh sửa Mẫu tin',
      failRoute: '/templates'
    },
    {
      id: 'b4', stepNo: 4, phase: 'process',
      title: 'Chiến dịch & Đẩy Hàng đợi Outbox',
      subtitle: 'Lập lịch Audience (tuân thủ giờ im lặng) & đẩy Outbox đa kênh',
      role: 'Vận hành',
      count: meta.campaigns,
      countLabel: 'chiến dịch',
      status: 'ok',
      to: '/campaigns'
    },
    {
      id: 'b5', stepNo: 5, phase: 'process',
      title: 'Tự động chuyển ZNS→SMS & Ngắt kết nối tự động',
      subtitle: 'Ngắt mạch cầu dao 0ms khi NCC lỗi & tự động chuyển kênh dự phòng',
      role: 'Hệ thống',
      count: openCircuits > 0 ? `${openCircuits} Circuit mở` : `${meta.providers.length} Closed`,
      pendingCount: openCircuits,
      status: openCircuits > 0 ? 'danger' : 'ok',
      to: '/providers',
      passLabel: 'Bước 7 · Phễu & SLA',
      passRoute: '/reports',
      failLabel: 'Xử lý Hàng đợi DLQ',
      failRoute: '/dlq?tab=reconcile'
    },
    {
      id: 'b6', stepNo: 6, phase: 'finance',
      title: 'Hàng đợi Lỗi DLQ & Đối soát Cước',
      subtitle: 'Sửa payload DLQ Requeue hàng loạt & đối soát cước nhà mạng',
      role: 'Kế toán',
      count: d.dlqActiveCount ?? 0,
      countLabel: 'DLQ',
      pendingCount: d.dlqActiveCount ?? 0,
      status: (d.dlqActiveCount ?? 0) > 0 ? 'warn' : 'ok',
      to: '/dlq?tab=reconcile',
      passLabel: 'Bước 7 · Báo cáo Phễu',
      passRoute: '/reports',
      failLabel: 'Kiểm tra Định tuyến',
      failRoute: '/routing'
    },
    {
      id: 'b7', stepNo: 7, phase: 'done',
      title: 'Phễu Giao tin, OTP, Mục tiêu phản hồi & Chi phí',
      subtitle: 'Theo dõi Acceptance/Delivered, tỷ lệ cứu vãn & tiết kiệm ZNS',
      role: 'Quản lý',
      count: `${deliveryRate}% đạt`,
      status: 'ok',
      to: '/reports'
    }
  ]

  return (
    <>
      <VinaWorkflowMap
        title="Bản đồ Luồng Thông báo Đa kênh & Outbox (7 Bước)"
        subtitle="Lọc theo vai trò hoặc bấm vào từng bước để đi thẳng tới màn hình kiểm soát, A/B Test, Ngắt kết nối tự động hay Đối soát cước."
        steps={workflowSteps}
        activeStepId="b1"
        onSelectStep={(step) => (step?.route || step?.to) && nav(step.route || step.to)}
      />

      <div className="kpi-grid">
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Tổng thông báo</span><div className="kpi-icon"><Icon name="send" size={17} /></div></div>
          <div className="kpi-val">{d.total}</div>
          <div className="kpi-sub"><span>Email · SMS · Zalo · Push · Webhook</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Đã đến người nhận</span><div className="kpi-icon"><Icon name="check" size={17} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--ok)' }}>{d.delivered}</div>
          <div className="kpi-sub"><span>Sent chờ xác nhận: {d.sent}</span><span className="delta-up">{d.total ? Math.round(((d.delivered + d.sent) / d.total) * 100) : 0}%</span></div>
        </div>
        <div className="kpi" style={{ cursor: 'pointer' }} onClick={() => nav('/dlq')}>
          <div className="kpi-top"><span className="kpi-label">Thất bại / DLQ tồn</span><div className="kpi-icon"><Icon name="dlq" size={17} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--err)' }}>{d.failed} <span className="muted" style={{ fontSize: 13 }}>({d.dlqActiveCount ?? 0} DLQ)</span></div>
          <div className="kpi-sub"><span>Auto-Fallback cứu vãn: {d.fallbackRescueRatePct ?? 0}%</span></div>
        </div>
        <div className="kpi" style={{ cursor: 'pointer' }} onClick={() => nav('/reports')}>
          <div className="kpi-top"><span className="kpi-label">Cước & Tiết kiệm ZNS</span><div className="kpi-icon"><Icon name="bar" size={17} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--brand)', fontSize: 19 }}>{fmtVnd(d.totalCostVnd)}</div>
          <div className="kpi-sub"><span>Tiết kiệm ZNS: {fmtVnd(d.znsSavingsVnd)}</span></div>
        </div>
      </div>

      <div className="charts-grid">
        <div className="card">
          <div className="card-header"><h2 className="card-title">Lưu lượng theo kênh gửi</h2><span className="pill">{d.byChannel.length} kênh hoạt động</span></div>
          <svg viewBox="0 0 460 155" style={{ width: '100%', height: 160 }} role="img" aria-label="Lưu lượng theo kênh">
            {d.byChannel.map((x, i) => {
              const y = 10 + i * 28
              const w = Math.max(10, (x.count / maxChan) * 255)
              return (
                <g key={x.channel}>
                  <text x="4" y={y + 14} fontSize="12" fill="#475569" fontWeight="600">{x.channel}</text>
                  <rect x="95" y={y + 3} width="255" height="15" rx="5" fill="#f0fdfa" />
                  <rect x="95" y={y + 3} width={w} height="15" rx="5" fill="#0f766e" />
                  <text x="364" y={y + 14} fontSize="12" fill="#0f172a" fontWeight="700">{x.count} tin</text>
                </g>
              )
            })}
            {d.byChannel.length === 0 && <text x="12" y="40" fontSize="13" fill="#64748b">Chưa có dữ liệu kênh gửi.</text>}
          </svg>
        </div>

        <div className="card">
          <div className="card-header"><h2 className="card-title">Phễu trạng thái giao nhận</h2></div>
          <svg viewBox="0 0 360 155" style={{ width: '100%', height: 160 }} role="img" aria-label="Phễu trạng thái">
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
            <span className="muted">Nhấp vào dòng để xem nội dung, Delivery/Retry Logs &amp; thao tác gửi lại</span>
          </div>
        </div>
        <div className="table-wrap">
          <table>
            <colgroup>
              <col style={{ width: 90 }} />
              <col style={{ width: 205 }} />
              <col style={{ width: 250 }} />
              <col style={{ width: 130 }} />
              <col style={{ width: 110 }} />
              <col style={{ width: 155 }} />
              <col style={{ width: 32 }} />
            </colgroup>
            <thead>
              <tr>
                <th>Kênh</th>
                <th>Người nhận</th>
                <th>Tiêu đề / Nội dung</th>
                <th>Nhà cung cấp</th>
                <th>Trạng thái</th>
                <th>Thời gian</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              {rows.slice(0, 8).map(n => (
                <tr key={n.id} className="clickable" onClick={() => setSelected(n)}>
                  <td><span className="badge primary">{n.channelText}</span></td>
                  <td><span className="cell-ellipsis mono" title={n.toAddress}>{n.toAddress}</span></td>
                  <td>
                    <span className="cell-ellipsis" title={`${n.subject || ''} ${n.body || ''}`}>
                      {n.subject ? <strong>{n.subject} </strong> : null}
                      <span className="muted">{n.body}</span>
                    </span>
                  </td>
                  <td className="muted">
                    <span className="cell-ellipsis">
                      {n.provider || '—'}{n.retryCount > 0 ? ` · retry ${n.retryCount}` : ''}
                    </span>
                  </td>
                  <td><Badge text={n.statusText} css={n.statusCss} /></td>
                  <td className="muted tnum">{fmtDateTime(n.createdAt)}</td>
                  <td className="right"><span className="row-arrow">›</span></td>
                </tr>
              ))}
              {rows.length === 0 && <tr><td colSpan={7} className="muted" style={{ padding: 20 }}>Chưa có dữ liệu thông báo.</td></tr>}
            </tbody>
          </table>
        </div>
      </div>

      {selected && <NotificationDetailDrawer n={selected} onClose={() => setSelected(null)} onChanged={load} />}
    </>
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
  if (!bi) return <div className="card muted">Đang tổng hợp báo cáo Delivery & Cost BI…</div>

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
