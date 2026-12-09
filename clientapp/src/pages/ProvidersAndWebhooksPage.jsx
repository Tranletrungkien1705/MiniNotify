import React, { useEffect, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { api, fmtDateTime } from '../api'
import { Badge, Field, Flash, Icon, Pager } from '../components/Ui'
import { useVinaPageExport } from '../vinacore-ui/index.js'

export function ProvidersPage() {
  const nav = useNavigate()
  const [sp, setSp] = useSearchParams()
  const [tab, setTabState] = useState(sp.get('tab') === 'orgs' ? 'orgs' : 'providers')
  const setTab = (next) => {
    setTabState(next)
    setSp({ tab: next }, { replace: true })
  }
  useEffect(() => {
    const t = sp.get('tab')
    if (t === 'providers' || t === 'orgs') setTabState(t)
  }, [sp])
  const [rows, setRows] = useState([])
  const [orgs, setOrgs] = useState([])
  const [msg, setMsg] = useState(null)

  const load = () => Promise.all([
    api.providersHealth().then(r => setRows(r.data || [])),
    api.orgs().then(r => setOrgs(r.data?.items || r.data || []))
  ]).catch(e => setMsg({ ok: false, text: e.message }))
  useEffect(() => { load() }, [])

  const act = async (fn) => {
    try { const r = await fn(); setMsg({ ok: true, text: r.data.msg }); load() }
    catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const closedCnt = rows.filter(r => r.circuitState === 'Closed').length
  const openCnt = rows.filter(r => r.circuitState === 'Open').length
  const avgLat = rows.length ? Math.round(rows.reduce((s, r) => s + r.avgLatencyMs, 0) / rows.length) : 0

  useVinaPageExport({
    title: tab === 'orgs' ? 'Tổ chức & API Keys Multi-Tenant' : 'Giám sát SLA Nhà cung cấp & Circuit Breaker',
    onExportExcel: () => tab === 'orgs'
      ? api.exportTableXlsx({
          title: 'Danh sách Tổ chức Multi-Tenant',
          sheetName: 'ToChucMultiTenant',
          fileName: 'MiniNotify-ToChuc-MultiTenant.xlsx',
          columns: [
            { header: 'Mã Org', key: 'code', width: 16 },
            { header: 'Tên tổ chức', key: 'name', width: 30 },
            { header: 'Gói cước', key: 'planTier', width: 14 },
            { header: 'Trạng thái', key: 'activeText', width: 14 }
          ],
          rows: orgs.map(o => ({ ...o, activeText: o.isActive ? 'Hoạt động' : 'Tạm khóa' }))
        })
      : api.exportTableXlsx({
          title: 'Báo cáo SLA Nhà cung cấp', sheetName: 'ProviderSLA', fileName: 'MiniNotify-Provider-SLA.xlsx',
          columns: [
            { header: 'Nhà cung cấp', key: 'providerCode', width: 16 }, { header: 'Kênh', key: 'channelText', width: 12 },
            { header: 'Trạng thái Circuit', key: 'circuitState', width: 14 }, { header: 'SLA Target (ms)', key: 'slaTargetMs', width: 15 },
            { header: 'Latency TB (ms)', key: 'avgLatencyMs', width: 15 }, { header: 'Tỷ lệ đạt %', key: 'successRatePct', width: 14 },
            { header: 'Lỗi gần nhất', key: 'lastErrorReason', width: 32 }
          ],
          rows
        }),
    onExportPdf: () => tab === 'orgs'
      ? api.exportTablePdf({
          title: 'DANH SÁCH TỔ CHỨC & API KEYS MULTI-TENANT',
          subtitle: `Tổng ${orgs.length} tổ chức`,
          fileName: 'MiniNotify-ToChuc-MultiTenant.pdf',
          columns: [
            { header: 'Mã Org', key: 'code', width: 16 },
            { header: 'Tên tổ chức', key: 'name', width: 32 },
            { header: 'Gói', key: 'planTier', width: 14 },
            { header: 'Trạng thái', key: 'activeText', width: 14 }
          ],
          rows: orgs.map(o => ({ ...o, activeText: o.isActive ? 'Hoạt động' : 'Tạm khóa' }))
        })
      : api.exportTablePdf({
          title: 'BÁO CÁO SLA NHÀ CUNG CẤP & CIRCUIT BREAKER', subtitle: `${rows.length} cổng kết nối`, fileName: 'MiniNotify-Provider-SLA.pdf',
          columns: [
            { header: 'Nhà CC', key: 'providerCode', width: 14 }, { header: 'Kênh', key: 'channelText', width: 10 },
            { header: 'Circuit', key: 'circuitState', width: 12 }, { header: 'Latency (ms)', key: 'avgLatencyMs', width: 12 },
            { header: 'Đạt %', key: 'successRatePct', width: 12 }
          ],
          rows
        })
  }, [tab, rows, orgs])

  return (
    <>
      <Flash msg={msg} />
      <div className="kpi-grid">
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Nhà cung cấp Hoạt động (Closed)</span><div className="kpi-icon"><Icon name="shield" size={17} /></div></div>
          <div className="kpi-val" style={{ color: 'var(--ok)' }}>{closedCnt} / {rows.length}</div>
          <div className="kpi-sub"><span>Sẵn sàng tiếp nhận lưu lượng chính</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Circuit Breaker Đang Ngắt (Open)</span><div className="kpi-icon"><Icon name="alert" size={17} /></div></div>
          <div className="kpi-val" style={{ color: openCnt > 0 ? 'var(--err)' : 'var(--ok)' }}>{openCnt}</div>
          <div className="kpi-sub"><span>Khi Mở sẽ kích hoạt Auto-Fallback ngay lập tức</span></div>
        </div>
        <div className="kpi">
          <div className="kpi-top"><span className="kpi-label">Độ trễ Trung bình Toàn Hub</span><div className="kpi-icon"><Icon name="clock" size={17} /></div></div>
          <div className="kpi-val">{avgLat} ms</div>
          <div className="kpi-sub"><span>SLA mục tiêu: &lt; 2.000 ms</span></div>
        </div>
      </div>

      <div className="tabs">
        <button type="button" className={`tab-btn ${tab === 'providers' ? 'active' : ''}`} onClick={() => setTab('providers')}>
          Nhà cung cấp ZNS/SMS/Email &amp; Circuit Breaker ({rows.length})
        </button>
        <button type="button" className={`tab-btn ${tab === 'orgs' ? 'active' : ''}`} onClick={() => setTab('orgs')}>
          Tổ chức &amp; API Keys Multi-Tenant ({orgs.length})
        </button>
      </div>

      {tab === 'providers' ? (
      <div className="card">
        <div className="card-header">
          <div>
            <h1 className="card-title">Giám sát SLA Nhà cung cấp &amp; Cầu dao Circuit Breaker (ZaloOA / SMSBrand / SMTP / FCM / Webhook)</h1>
            <div className="muted">Ngắt mạch chủ động nhà cung cấp gặp sự cố để Smart Routing bỏ qua ngay và định tuyến sang kênh dự phòng trong 0ms</div>
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr><th>Nhà cung cấp</th><th>Kênh</th><th>Circuit Breaker</th><th className="right">Latency / SLA</th><th className="right">Tỷ lệ đạt</th><th>Lỗi gần nhất</th><th className="right">Điều khiển Circuit</th></tr>
            </thead>
            <tbody>
              {rows.map(p => (
                <tr key={p.id}>
                  <td className="mono" style={{ fontWeight: 700 }}>{p.providerCode}</td>
                  <td><span className="badge primary">{p.channelText}</span></td>
                  <td><Badge text={p.circuitState} css={p.circuitState === 'Closed' ? 'success' : p.circuitState === 'HalfOpen' ? 'warning' : 'danger'} /></td>
                  <td className="right tnum">
                    <strong style={{ color: p.avgLatencyMs <= p.slaTargetMs ? 'var(--ok)' : 'var(--err)' }}>{p.avgLatencyMs}ms</strong> / {p.slaTargetMs}ms
                  </td>
                  <td className="right tnum"><strong>{p.successRatePct}%</strong></td>
                  <td className="muted">{p.lastErrorCode ? `[${p.lastErrorCode}] ${p.lastErrorReason}` : 'Ổn định'}</td>
                  <td className="right">
                    <div className="row" style={{ justifyContent: 'flex-end', gap: 5 }}>
                      <button type="button" className="btn ghost xs" onClick={() => act(() => api.probeProvider(p.providerCode))}>Probe</button>
                      {p.circuitState !== 'Open'
                        ? <button type="button" className="btn danger xs" onClick={() => act(() => api.tripProvider(p.providerCode, 'Ngắt mạch kiểm thử từ Admin'))}>Ngắt (Trip Open)</button>
                        : <button type="button" className="btn success xs" onClick={() => act(() => api.resetProvider(p.providerCode))}>Đóng lại (Reset)</button>
                      }
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
      ) : (
      <div className="card">
        <div className="card-header">
          <div>
            <h1 className="card-title">Quản trị Tổ chức (Multi-Tenant) &amp; Cấu hình Kết nối Nhà mạng</h1>
            <div className="muted">Chuyển đổi Tenant đang hoạt động, kiểm tra API Key &amp; trạng thái kích hoạt trước khi cấu hình mẫu tin</div>
          </div>
          <button type="button" className="btn sm" onClick={() => nav('/masters/orgs')}>
            <Icon name="org" size={14} /> Mở Quản trị Tổ chức Đầy đủ
          </button>
        </div>
        <div className="table-wrap">
          <table>
            <thead><tr><th>Mã Org</th><th>Tên Tổ chức</th><th>API Key</th><th>Trạng thái</th><th className="right">Thao tác</th></tr></thead>
            <tbody>
              {orgs.map(o => (
                <tr key={o.id}>
                  <td className="mono" style={{ fontWeight: 700 }}>{o.code}</td>
                  <td><strong>{o.name}</strong></td>
                  <td className="mono muted">{o.apiKey ? `${o.apiKey.slice(0, 14)}...` : '—'}</td>
                  <td><Badge text={o.isActive ? 'Hoạt động' : 'Tạm khóa'} css={o.isActive ? 'success' : 'secondary'} /></td>
                  <td className="right">
                    <button type="button" className="btn ghost xs" onClick={async () => { await api.switchOrg(o.id); window.location.reload() }}>
                      Chuyển sang Tenant này
                    </button>
                  </td>
                </tr>
              ))}
              {orgs.length === 0 && <tr><td colSpan={5} className="muted" style={{ padding: 20 }}>Chưa có dữ liệu tổ chức.</td></tr>}
            </tbody>
          </table>
        </div>
      </div>
      )}
    </>
  )
}

export function WebhooksPage() {
  const [paged, setPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [verifyReq, setVerifyReq] = useState({
    targetUrl: 'https://oms.minishop.vn/hooks/3pl',
    eventType: 'order.paid',
    secret: 'whsec_mininotify_demo_2026',
    payload: '{"event":"order.paid","orderCode":"DH-2604-1012","amount":1450000}',
    signatureHex: ''
  })
  const [verifyRes, setVerifyRes] = useState(null)
  const [msg, setMsg] = useState(null)

  const load = async (p = page, ps = pageSize) => {
    try { const r = await api.webhookLogs({ q: q.trim() || null, page: p, pageSize: ps }); setPaged(r.data) }
    catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  useEffect(() => { load(page, pageSize) }, [page, pageSize])

  const verify = async () => {
    try {
      const r = await api.verifyWebhook(verifyReq)
      setVerifyRes(r.data)
      setMsg({ ok: r.data.verified, text: r.data.msg })
      load(1, pageSize)
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const dispatch = async () => {
    try {
      const r = await api.dispatchWebhook({ targetUrl: verifyReq.targetUrl, eventType: verifyReq.eventType, payload: verifyReq.payload, secret: verifyReq.secret })
      setMsg({ ok: r.data.ok, text: r.data.msg })
      if (r.data.log?.signatureHex) setVerifyReq(prev => ({ ...prev, signatureHex: r.data.log.signatureHex }))
      load(1, pageSize)
    } catch (e) { setMsg({ ok: false, text: e.message }); load(1, pageSize) }
  }

  const replay = async (id) => {
    try {
      const r = await api.replayWebhook(id)
      setMsg({ ok: true, text: r.data.msg })
      load()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const rows = paged.items || []

  useVinaPageExport({
    title: 'Webhook HMAC-SHA256 & Replay Studio',
    onExportExcel: () => api.exportTableXlsx({
      title: 'Nhật ký Webhook HMAC-SHA256', sheetName: 'WebhookLogs', fileName: 'MiniNotify-Webhooks.xlsx',
      columns: [
        { header: 'ID', key: 'id', width: 8 }, { header: 'Sự kiện', key: 'eventType', width: 20 },
        { header: 'Target URL', key: 'targetUrl', width: 34 }, { header: 'HMAC Verified', key: 'verified', width: 12 },
        { header: 'HTTP', key: 'httpStatus', width: 10 }, { header: 'Lần thử', key: 'attemptCount', width: 10 },
        { header: 'Signature Hex', key: 'signatureHex', width: 36 }
      ],
      rows
    }),
    onExportPdf: () => api.exportTablePdf({
      title: 'NHẬT KÝ KÝ SỐ & REPLAY WEBHOOK', subtitle: `Tổng ${paged.totalCount} sự kiện`, fileName: 'MiniNotify-Webhooks.pdf',
      columns: [
        { header: 'ID', key: 'id', width: 8 }, { header: 'Sự kiện', key: 'eventType', width: 18 },
        { header: 'Target URL', key: 'targetUrl', width: 30 }, { header: 'HTTP', key: 'httpStatus', width: 10 },
        { header: 'Verified', key: 'verified', width: 10 }
      ],
      rows
    })
  }, [rows, paged.totalCount])

  return (
    <>
      <Flash msg={msg} />
      <div className="card">
        <div className="card-header">
          <div>
            <h1 className="card-title">Webhook Signature Verification (HMAC-SHA256) &amp; Replay Studio</h1>
            <div className="muted">Kiểm chứng chữ ký số HMAC-SHA256 chống giả mạo payload, kiểm tra SSRF &amp; Replay lại sự kiện webhook thất bại</div>
          </div>
        </div>

        <div className="form-grid" style={{ marginBottom: 10 }}>
          <Field label="Target URL (SSRF-guarded)"><input className="mono" value={verifyReq.targetUrl} onChange={e => setVerifyReq({ ...verifyReq, targetUrl: e.target.value })} /></Field>
          <Field label="Event Type"><input className="mono" value={verifyReq.eventType} onChange={e => setVerifyReq({ ...verifyReq, eventType: e.target.value })} /></Field>
          <Field label="Signing Secret"><input className="mono" value={verifyReq.secret} onChange={e => setVerifyReq({ ...verifyReq, secret: e.target.value })} /></Field>
        </div>
        <div className="form-grid" style={{ marginBottom: 10 }}>
          <Field label="JSON Payload"><textarea rows={2} className="mono" value={verifyReq.payload} onChange={e => setVerifyReq({ ...verifyReq, payload: e.target.value })} /></Field>
          <Field label="X-Hub-Signature (SHA-256 hex cần xác thực)"><textarea rows={2} className="mono" value={verifyReq.signatureHex} onChange={e => setVerifyReq({ ...verifyReq, signatureHex: e.target.value })} placeholder="Dán hex HMAC-SHA256 hoặc bấm Phát Webhook Ký Số để tự sinh..." /></Field>
        </div>
        <div className="row" style={{ gap: 8, marginBottom: verifyRes ? 10 : 0 }}>
          <button type="button" className="btn sm" onClick={dispatch}><Icon name="send" size={14} /> Phát & Ký HMAC-SHA256</button>
          <button type="button" className="btn ghost sm" onClick={verify}><Icon name="shield" size={14} /> Kiểm chứng Chữ ký</button>
          {verifyRes && !verifyRes.verified && (
            <button type="button" className="btn gray sm" onClick={() => setVerifyReq(prev => ({ ...prev, signatureHex: verifyRes.expectedHex }))}>
              Điền Hash chuẩn để thử khớp
            </button>
          )}
        </div>
        {verifyRes && (
          <div className={`flash ${verifyRes.verified ? 'ok' : 'err'}`} style={{ marginBottom: 0 }}>
            <span><strong>{verifyRes.msg}</strong> Expected: <span className="mono">{verifyRes.expectedHex}</span></span>
          </div>
        )}
      </div>

      <div className="card">
        <div className="card-header">
          <h2 className="card-title">Lịch sử Gửi & Xác minh Webhook</h2>
          <div className="row">
            <input style={{ width: 240 }} placeholder="Tìm URL, event, payload..." value={q} onChange={e => setQ(e.target.value)} onKeyDown={e => e.key === 'Enter' && load(1, pageSize)} />
            <button type="button" className="btn ghost sm" onClick={() => load(1, pageSize)}><Icon name="search" size={14} /></button>
          </div>
        </div>
        <div className="table-wrap">
          <table>
            <thead><tr><th>Sự kiện</th><th>Target URL</th><th>HMAC-SHA256</th><th>HTTP</th><th className="right">Lần thử</th><th>Thời gian</th><th className="right">Replay</th></tr></thead>
            <tbody>
              {rows.map(w => (
                <tr key={w.id}>
                  <td className="mono" style={{ fontWeight: 700 }}>{w.eventType}</td>
                  <td className="mono muted">{w.targetUrl}</td>
                  <td>
                    <Badge text={w.verified ? 'Hợp lệ' : 'Không khớp'} css={w.verified ? 'success' : 'danger'} />
                    <div className="mono muted" style={{ fontSize: 10.5 }}>{(w.signatureHex || '').slice(0, 18)}…</div>
                  </td>
                  <td><Badge text={`HTTP ${w.httpStatus}`} css={w.httpStatus >= 200 && w.httpStatus < 300 ? 'success' : 'danger'} /></td>
                  <td className="right tnum">{w.attemptCount}</td>
                  <td className="muted tnum">{fmtDateTime(w.replayedAt || w.createdAt)}</td>
                  <td className="right">
                    <button type="button" className="btn ghost xs" onClick={() => replay(w.id)}><Icon name="refresh" size={12} /> Replay</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <Pager page={paged.page} pageSize={pageSize} totalCount={paged.totalCount} totalPages={paged.totalPages} onPage={setPage} onPageSize={ps => { setPageSize(ps); setPage(1) }} />
      </div>
    </>
  )
}
