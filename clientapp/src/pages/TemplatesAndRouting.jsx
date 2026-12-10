import React, { useEffect, useMemo, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { api, CHANNELS, fmtDateTime, fmtVnd } from '../api'
import { Badge, Drawer, Field, Flash, Icon, Modal, Pager } from '../components/Ui'
import { useVinaPageExport } from '../vinacore-ui/index.js'

const CARRIER_RATES = [
  { carrier: 'Zalo Cloud (ZNS)', channel: 'Zalo ZNS', tier: 'OTP / Xác thực COD', unitVnd: 220, sla: '< 1.2s · Mục tiêu phản hồi 99.9%', note: 'Tiết kiệm ~70% so với SMS OTP Brandname' },
  { carrier: 'Zalo Cloud (ZNS)', channel: 'Zalo ZNS', tier: 'Giao dịch / Vận đơn', unitVnd: 300, sla: '< 1.8s · CTA Nút bấm', note: 'Hỗ trợ QR, theo dõi đơn hàng, đánh giá CSAT' },
  { carrier: 'Viettel Brandname', channel: 'SMS CSKH', tier: 'OTP / CSKH (160 ký tự)', unitVnd: 750, sla: '< 2.5s · 3 nhà mạng', note: 'Tự động Fallback khi khách không có Zalo' },
  { carrier: 'VNPT / MobiFone SMS', channel: 'SMS CSKH', tier: 'Tin nhắn Thương hiệu (QC/CSKH)', unitVnd: 820, sla: '< 3.0s · Chặn giờ im lặng', note: 'Tính thêm segment nếu vượt 160 GSM-7 / 70 Unicode' },
  { carrier: 'AWS SES / VinaSMTP', channel: 'Email', tier: 'Giao dịch / Hóa đơn TT78', unitVnd: 15, sla: 'DKIM/SPF · Đính kèm PDF/XML', note: 'Chi phí cực thấp cho chứng từ điện tử' },
  { carrier: 'Firebase FCM / APNs', channel: 'Push / Hook', tier: 'App Push & Webhook HMAC', unitVnd: 0, sla: '< 300ms · Miễn phí cước', note: 'Ưu tiên cho app nội bộ & đồng bộ OMS/ERP' }
]

export function Templates() {
  const nav = useNavigate()
  const [sp, setSp] = useSearchParams()
  const [pageTab, setPageTabState] = useState(sp.get('tab') === 'pricing' ? 'pricing' : 'templates')
  const setPageTab = (next) => {
    setPageTabState(next)
    setSp({ tab: next }, { replace: true })
  }
  useEffect(() => {
    const t = sp.get('tab')
    if (t === 'templates' || t === 'pricing') setPageTabState(t)
  }, [sp])
  const [simVolume, setSimVolume] = useState(50000)
  const [simZnsShare, setSimZnsShare] = useState(75)
  const [paged, setPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [q, setQ] = useState('')
  const [channel, setChannel] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [edit, setEdit] = useState(null)
  const [msg, setMsg] = useState(null)

  const load = async () => {
    try {
      const r = await api.templates({
        q: q.trim() || null,
        channel: channel === '' ? null : Number(channel),
        page,
        pageSize
      })
      setPaged(r.data)
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  useEffect(() => { load() }, [q, channel, page, pageSize])

  const remove = async (e, t) => {
    e.stopPropagation()
    if (!confirm(`Xóa mẫu ${t.code} (${t.name})?`)) return
    try {
      const r = await api.deleteTemplate(t.id)
      setMsg({ ok: true, text: r.data.msg })
      load()
    } catch (ex) { setMsg({ ok: false, text: ex.message }) }
  }

  const znsCount = Math.round((Number(simVolume || 0) * Number(simZnsShare || 0)) / 100)
  const smsFallbackCount = Math.max(0, Number(simVolume || 0) - znsCount)
  const hybridCost = znsCount * 220 + smsFallbackCount * 750
  const allSmsCost = Number(simVolume || 0) * 780
  const monthlySaving = Math.max(0, allSmsCost - hybridCost)

  useVinaPageExport({
    title: pageTab === 'pricing' ? 'Bảng giá Nhà mạng & Dự toán Cước ZNS/SMS' : 'Danh sách Mẫu thông báo đa kênh',
    onExportExcel: () => {
      if (pageTab === 'pricing') {
        return api.exportTableXlsx({
          title: 'Bảng giá Nhà mạng & Dự toán Cước ZNS/SMS',
          sheetName: 'BangGiaCuoc',
          fileName: 'bang-gia-cuoc-zns-sms.xlsx',
          columns: [
            { header: 'Nhà cung cấp / Cổng', key: 'carrier', width: 24 },
            { header: 'Kênh', key: 'channel', width: 14 },
            { header: 'Phân hạng', key: 'tier', width: 28 },
            { header: 'Đơn giá (VNĐ)', key: 'unitVnd', width: 15 },
            { header: 'Mục tiêu phản hồi & Cam kết', key: 'sla', width: 28 },
            { header: 'Ghi chú tối ưu', key: 'note', width: 42 }
          ],
          rows: CARRIER_RATES
        })
      }
      return api.exportTableXlsx({
        title: 'Danh sách Mẫu thông báo',
        sheetName: 'MauThongBao',
        fileName: 'mau-thong-bao.xlsx',
        columns: [
          { header: 'Mã mẫu', key: 'code', width: 20 },
          { header: 'Tên mẫu', key: 'name', width: 30 },
          { header: 'Kênh', key: 'channelText', width: 12 },
          { header: 'Phân loại', key: 'category', width: 14 },
          { header: 'Version', key: 'version', width: 10 },
          { header: 'Tiêu đề', key: 'subject', width: 30 },
          { header: 'Nội dung', key: 'body', width: 45 },
          { header: 'Kích hoạt', key: 'active', width: 12 }
        ],
        rows: paged.items || []
      })
    },
    onExportPdf: () => {
      if (pageTab === 'pricing') {
        return api.exportTablePdf({
          title: 'BẢNG GIÁ NHÀ MẠNG & DỰ TOÁN CƯỚC ZNS / SMS',
          subtitle: `Dự kiến ${Number(simVolume || 0).toLocaleString('vi-VN')} tin (${simZnsShare}% ZNS) · Tiết kiệm ${fmtVnd(monthlySaving)}/tháng`,
          fileName: 'bang-gia-cuoc-zns-sms.pdf',
          columns: [
            { header: 'Nhà cung cấp', key: 'carrier', width: 20 },
            { header: 'Kênh', key: 'channel', width: 12 },
            { header: 'Phân hạng', key: 'tier', width: 24 },
            { header: 'Đơn giá (đ)', key: 'unitVnd', width: 12 },
            { header: 'Mục tiêu phản hồi', key: 'sla', width: 24 }
          ],
          rows: CARRIER_RATES
        })
      }
      return api.exportTablePdf({
        title: 'DANH SÁCH MẪU THÔNG BÁO ĐA KÊNH',
        subtitle: `Tổng ${paged.totalCount} mẫu cấu hình`,
        fileName: 'mau-thong-bao.pdf',
        columns: [
          { header: 'Mã mẫu', key: 'code', width: 16 },
          { header: 'Tên mẫu', key: 'name', width: 24 },
          { header: 'Kênh', key: 'channelText', width: 10 },
          { header: 'Phân loại', key: 'category', width: 12 },
          { header: 'Tiêu đề', key: 'subject', width: 22 },
          { header: 'Kích hoạt', key: 'active', width: 10 }
        ],
        rows: paged.items || []
      })
    }
  }, [pageTab, paged.items, paged.totalCount, simVolume, simZnsShare, monthlySaving])

  return (
    <>
      <Flash msg={msg} />
      <div className="tabs">
        <button type="button" className={`tab-btn ${pageTab === 'templates' ? 'active' : ''}`} onClick={() => setPageTab('templates')}>
          Soạn Mẫu tin &amp; Live Variable Tester ({paged.totalCount})
        </button>
        <button type="button" className={`tab-btn ${pageTab === 'pricing' ? 'active' : ''}`} onClick={() => setPageTab('pricing')}>
          Bảng giá Nhà mạng &amp; Dự toán Cước ZNS/SMS
        </button>
      </div>

      {pageTab === 'pricing' ? (
        <div className="card">
          <div className="card-header">
            <div>
              <h1 className="card-title">Bảng giá Nhà mạng &amp; Bộ Dự toán Chi phí Kênh (ZNS vs SMS Brandname)</h1>
              <div className="muted">So sánh đơn giá cước thực tế giữa Zalo ZNS, SMS Brandname (Viettel/VNPT/MobiFone), Email &amp; Push trước khi chốt mẫu chiến dịch</div>
            </div>
            <button type="button" className="btn sm" onClick={() => setPageTab('templates')}>
              <Icon name="tpl" size={14} /> Quay lại Soạn Mẫu
            </button>
          </div>

          <div className="filter-bar">
            <div className="f-item" style={{ maxWidth: 220 }}>
              <label>Sản lượng dự kiến / tháng (tin)</label>
              <input type="number" min="100" step="1000" value={simVolume} onChange={e => setSimVolume(Number(e.target.value || 0))} />
            </div>
            <div className="f-item" style={{ maxWidth: 240 }}>
              <label>Tỷ lệ phát thành công qua Zalo ZNS ({simZnsShare}%)</label>
              <input type="range" min="0" max="100" value={simZnsShare} onChange={e => setSimZnsShare(Number(e.target.value))} />
            </div>
            <div className="kpi" style={{ padding: '8px 14px', minWidth: 210 }}>
              <div className="kpi-label">Chi phí Hybrid (ZNS + SMS)</div>
              <div className="kpi-val" style={{ fontSize: 17 }}>{fmtVnd(hybridCost)}</div>
            </div>
            <div className="kpi" style={{ padding: '8px 14px', minWidth: 210 }}>
              <div className="kpi-label">Tiết kiệm so với 100% SMS</div>
              <div className="kpi-val" style={{ fontSize: 17, color: 'var(--ok)' }}>{fmtVnd(monthlySaving)}</div>
            </div>
          </div>

          <div className="table-wrap">
            <table>
              <thead><tr><th>Nhà cung cấp / Cổng</th><th>Kênh</th><th>Loại tin / Phân hạng</th><th className="right">Đơn giá / tin</th><th>Mục tiêu phản hồi &amp; Cam kết</th><th>Ghi chú tối ưu</th></tr></thead>
              <tbody>
                {CARRIER_RATES.map((r, i) => (
                  <tr key={i}>
                    <td><strong>{r.carrier}</strong></td>
                    <td><span className="badge primary">{r.channel}</span></td>
                    <td>{r.tier}</td>
                    <td className="right tnum" style={{ fontWeight: 700, color: r.unitVnd <= 300 ? 'var(--ok)' : 'var(--text)' }}>{fmtVnd(r.unitVnd)}</td>
                    <td className="muted">{r.sla}</td>
                    <td className="muted">{r.note}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      ) : (
      <>
      <div className="card">
        <div className="card-header">
          <h1 className="card-title">Mẫu thông báo, Phiên bản & Live Variable Tester</h1>
          <div className="row" style={{ gap: 8 }}>
            <button type="button" className="btn sm" onClick={() => setEdit({ id: 0, code: '', name: '', channel: 2, category: 'Transactional', subject: '', body: '', externalTemplateId: '', sampleDataJson: '{}', active: true })}>
              <Icon name="plus" size={14} /> Thêm mẫu mới
            </button>
          </div>
        </div>

        <div className="filter-bar">
          <div className="f-item" style={{ minWidth: 220 }}>
            <label>Tìm mã mẫu / tên mẫu / nội dung</label>
            <input placeholder="VD: ZNS_COD, OTP, QinvoiceLite..." value={q} onChange={e => { setQ(e.target.value); setPage(1) }} />
          </div>
          <div className="f-item" style={{ maxWidth: 165 }}>
            <label>Kênh</label>
            <select value={channel} onChange={e => { setChannel(e.target.value); setPage(1) }}>
              <option value="">— Tất cả kênh —</option>
              {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
            </select>
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <colgroup>
              <col style={{ width: 175 }} />
              <col style={{ width: 220 }} />
              <col style={{ width: 90 }} />
              <col style={{ width: 115 }} />
              <col style={{ width: 70 }} />
              <col />
              <col style={{ width: 105 }} />
              <col style={{ width: 52 }} />
            </colgroup>
            <thead>
              <tr><th>Mã mẫu</th><th>Tên mẫu</th><th>Kênh</th><th>Phân loại</th><th>Ver</th><th>Tiêu đề</th><th>Trạng thái</th><th></th></tr>
            </thead>
            <tbody>
              {(paged.items || []).map(t => (
                <tr key={t.id} className="clickable" onClick={() => setEdit(t)}>
                  <td className="mono" style={{ fontWeight: 600 }}><span className="cell-ellipsis" title={t.code}>{t.code}</span></td>
                  <td><span className="cell-ellipsis" title={t.name}><strong>{t.name}</strong></span></td>
                  <td><span className="badge primary">{t.channelText}</span></td>
                  <td><span className="pill">{t.category || 'Transactional'}</span></td>
                  <td className="mono">v{t.version || 1}</td>
                  <td className="muted"><span className="cell-ellipsis" title={t.subject || t.body}>{t.subject || t.body}</span></td>
                  <td>{t.active ? <Badge text="Hoạt động" css="success" /> : <Badge text="Tạm tắt" css="secondary" />}</td>
                  <td className="right">
                    <button type="button" className="btn gray xs" title="Xóa" onClick={e => remove(e, t)}><Icon name="trash" size={12} /></button>
                  </td>
                </tr>
              ))}
              {(paged.items || []).length === 0 && <tr><td colSpan={8} className="muted" style={{ padding: 20 }}>Chưa có mẫu thông báo phù hợp.</td></tr>}
            </tbody>
          </table>
        </div>

        <Pager page={paged.page} pageSize={paged.pageSize} totalCount={paged.totalCount} totalPages={paged.totalPages} onPage={setPage} onPageSize={s => { setPageSize(s); setPage(1) }} />
      </div>
      </>
      )}

      {edit && (
        <TemplateDrawer
          t={edit}
          onClose={() => setEdit(null)}
          onSaved={(text) => { setEdit(null); setMsg({ ok: true, text: text || 'Đã lưu mẫu.' }); load() }}
          onUse={(code) => { setEdit(null); nav(`/send?tpl=${encodeURIComponent(code)}`) }}
        />
      )}
    </>
  )
}

function TemplateDrawer({ t, onClose, onSaved, onUse }) {
  const [tab, setTab] = useState('edit')
  const [f, setF] = useState({ ...t })
  const [versions, setVersions] = useState([])
  const [varValues, setVarValues] = useState(() => {
    try { return JSON.parse(t.sampleDataJson || '{}') } catch { return {} }
  })
  const [previewRes, setPreviewRes] = useState(null)
  const [err, setErr] = useState('')
  const [okMsg, setOkMsg] = useState('')

  const up = (k, v) => setF({ ...f, [k]: v })
  const vars = useMemo(() =>
    Array.from(new Set([...((f.subject || '') + ' ' + (f.body || '')).matchAll(/\{\{\s*(\w+)\s*\}\}/g)].map(m => m[1]))),
  [f.subject, f.body])

  const loadVersions = () => {
    if (f.id > 0) api.templateVersions(f.id).then(r => setVersions(r.data || [])).catch(() => {})
  }

  const runPreview = async () => {
    try {
      setErr('')
      const r = await api.previewTemplate(f.id || 0, {
        id: f.id || 0,
        channel: Number(f.channel),
        subject: f.subject,
        body: f.body,
        data: varValues
      })
      setPreviewRes(r.data)
    } catch (e) { setErr(e.message) }
  }

  useEffect(() => {
    if (tab === 'preview') runPreview()
    if (tab === 'versions') loadVersions()
  }, [tab])

  const save = async () => {
    try {
      setErr('')
      if (!f.name.trim()) { setErr('Cần nhập tên mẫu.'); return }
      const r = await api.saveTemplate({
        ...f,
        channel: Number(f.channel),
        sampleDataJson: JSON.stringify(varValues)
      })
      onSaved(r.data?.msg)
    } catch (e) { setErr(e.message) }
  }

  const publishVer = async (v) => {
    try {
      const r = await api.publishTemplateVersion(f.id, v.id)
      setF(prev => ({ ...prev, subject: v.subject, body: v.body, version: v.version, active: true }))
      setOkMsg(r.data.msg)
      loadVersions()
    } catch (e) { setErr(e.message) }
  }

  return (
    <Drawer title={f.id ? `Mẫu ${f.code} (v${f.version || 1})` : 'Tạo mẫu thông báo mới'} subtitle={f.name || 'Cấu hình nội dung, Variable Tester & Phiên bản'} onClose={onClose}
      footer={
        <>
          {f.id > 0 && <button type="button" className="btn ghost sm" onClick={() => onUse(f.code)}>Dùng mẫu này để gửi</button>}
          <button type="button" className="btn sm" onClick={save}>Lưu mẫu thông báo</button>
        </>
      }>
      <div className="tabs" style={{ marginBottom: 12 }}>
        <button type="button" className={`tab-btn ${tab === 'edit' ? 'active' : ''}`} onClick={() => setTab('edit')}>Nội dung & Biến</button>
        <button type="button" className={`tab-btn ${tab === 'preview' ? 'active' : ''}`} onClick={() => setTab('preview')}>Live Preview & Đếm Segment</button>
        {f.id > 0 && <button type="button" className={`tab-btn ${tab === 'versions' ? 'active' : ''}`} onClick={() => setTab('versions')}>Lịch sử Phiên bản</button>}
      </div>

      {err && <Flash msg={{ ok: false, text: err }} />}
      {okMsg && <Flash msg={{ ok: true, text: okMsg }} />}

      {tab === 'edit' && (
        <>
          <div className="form-grid" style={{ marginBottom: 12 }}>
            <Field label="Mã mẫu"><input className="mono" value={f.code} onChange={e => up('code', e.target.value)} placeholder="VD: ORDER_PAID" /></Field>
            <Field label="Tên mẫu *"><input value={f.name} onChange={e => up('name', e.target.value)} /></Field>
            <Field label="Kênh gửi">
              <select value={f.channel} onChange={e => up('channel', e.target.value)}>
                {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
              </select>
            </Field>
            <Field label="Phân loại">
              <select value={f.category || 'Transactional'} onChange={e => up('category', e.target.value)}>
                <option value="Transactional">Transactional (Giao dịch)</option>
                <option value="OTP">OTP (Bảo mật P0)</option>
                <option value="Marketing">Marketing (NĐ 91)</option>
              </select>
            </Field>
            <Field label="External Template ID (ZNS/Brandname)">
              <input className="mono" value={f.externalTemplateId || ''} onChange={e => up('externalTemplateId', e.target.value)} placeholder="VD: ZNS-318902" />
            </Field>
          </div>
          <Field label="Tiêu đề (Email / Push / Webhook Event)"><input value={f.subject} onChange={e => up('subject', e.target.value)} /></Field>
          <div style={{ marginTop: 10 }}>
            <Field label="Nội dung (dùng {{ten_bien}})"><textarea rows={5} value={f.body} onChange={e => up('body', e.target.value)} /></Field>
          </div>
          {vars.length > 0 && (
            <div style={{ marginTop: 10 }}>
              <div className="muted" style={{ marginBottom: 4 }}>Biến phát hiện trong mẫu ({vars.length}):</div>
              <div className="row" style={{ gap: 6 }}>{vars.map(v => <span key={v} className="badge primary mono">{`{{${v}}}`}</span>)}</div>
            </div>
          )}
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 12 }}>
            <input type="checkbox" checked={f.active} onChange={e => up('active', e.target.checked)} />
            <span>Kích hoạt sử dụng mẫu này</span>
          </label>
        </>
      )}

      {tab === 'preview' && (
        <>
          <div className="section-h" style={{ marginTop: 0 }}>
            <span>Nhập giá trị biến thử nghiệm (Live Variable Tester)</span>
            <button type="button" className="btn ghost xs" onClick={runPreview}><Icon name="refresh" size={12} /> Render lại</button>
          </div>
          {vars.length > 0 ? (
            <div className="form-grid" style={{ marginBottom: 12 }}>
              {vars.map(v => (
                <Field key={v} label={`{{${v}}}`}>
                  <input value={varValues[v] ?? ''} onChange={e => setVarValues({ ...varValues, [v]: e.target.value })} placeholder={`Nhập giá trị ${v}...`} />
                </Field>
              ))}
            </div>
          ) : <div className="muted" style={{ marginBottom: 12 }}>Mẫu chưa có biến {'{{var}}'}.</div>}

          {previewRes && (
            <>
              <div className="sms-counter" style={{ marginBottom: 12 }}>
                <span className="badge primary">{previewRes.encoding}</span>
                <span className="tnum"><strong>{previewRes.charCount}</strong> ký tự</span>
                <span className="tnum"><strong>{previewRes.segments}</strong> segment ({previewRes.singleSegmentLimit}/{previewRes.concatSegmentLimit})</span>
                <span className="tnum" style={{ marginLeft: 'auto', fontWeight: 700, color: 'var(--brand)' }}>Cước dự kiến: {fmtVnd(previewRes.estimatedCostVnd)}</span>
              </div>

              <div className="preview-card">
                <div className="row" style={{ justifyContent: 'space-between', marginBottom: 6 }}>
                  <span className="badge primary">{CHANNELS[Number(f.channel)]} Preview</span>
                  <span className="muted mono">{f.code || 'PREVIEW'}</span>
                </div>
                {previewRes.renderedSubject && <div style={{ fontWeight: 700, marginBottom: 6 }}>{previewRes.renderedSubject}</div>}
                <div style={{ whiteSpace: 'pre-wrap', fontSize: 13 }}>{previewRes.renderedBody}</div>
              </div>
            </>
          )}
        </>
      )}

      {tab === 'versions' && (
        <>
          <div className="muted" style={{ marginBottom: 10 }}>
            Mỗi lần thay đổi Tiêu đề/Nội dung mẫu sẽ tự động tạo phiên bản mới bất biến. Bạn có thể kích hoạt/khôi phục lại bất kỳ phiên bản nào.
          </div>
          <div className="table-wrap">
            <table>
              <colgroup>
                <col style={{ width: 65 }} />
                <col />
                <col style={{ width: 140 }} />
                <col style={{ width: 110 }} />
              </colgroup>
              <thead><tr><th>Ver</th><th>Nội dung snapshot</th><th>Thời gian</th><th className="right">Thao tác</th></tr></thead>
              <tbody>
                {versions.map(v => (
                  <tr key={v.id}>
                    <td className="mono"><strong>v{v.version}</strong></td>
                    <td>
                      <div className="cell-ellipsis" title={v.body}><strong>{v.changeNote || 'Snapshot'}</strong>: {v.body}</div>
                    </td>
                    <td className="muted tnum" style={{ fontSize: 11.5 }}>{fmtDateTime(v.createdAt)}</td>
                    <td className="right">
                      {v.version === f.version
                        ? <Badge text="Đang dùng" css="success" />
                        : <button type="button" className="btn ghost xs" onClick={() => publishVer(v)}>Khôi phục</button>}
                    </td>
                  </tr>
                ))}
                {versions.length === 0 && <tr><td colSpan={4} className="muted" style={{ padding: 16 }}>Chưa có lịch sử phiên bản.</td></tr>}
              </tbody>
            </table>
          </div>
        </>
      )}
    </Drawer>
  )
}

export function RoutingRules() {
  const [paged, setPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [edit, setEdit] = useState(null)
  const [msg, setMsg] = useState(null)

  const load = async () => {
    try {
      const r = await api.routingRules({ q: q.trim() || null, page, pageSize })
      setPaged(r.data)
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  useEffect(() => { load() }, [q, page, pageSize])

  useVinaPageExport({
    title: 'Luật Định tuyến Đa kênh & Auto-Fallback',
    onExportExcel: () => api.exportTableXlsx({
      title: 'Danh sách Luật định tuyến Fallback',
      sheetName: 'RoutingRules',
      fileName: 'routing-rules.xlsx',
      columns: [
        { header: 'Mã luật', key: 'code', width: 18 },
        { header: 'Tên luật', key: 'name', width: 28 },
        { header: 'Sự kiện', key: 'eventType', width: 16 },
        { header: 'Kênh chính', key: 'primaryChannelText', width: 12 },
        { header: 'Chuỗi Fallback', key: 'fallbackChain', width: 26 },
        { header: 'Max Retry', key: 'maxRetries', width: 10 },
        { header: 'Cước chính', key: 'costPerPrimaryVnd', width: 14 }
      ],
      rows: paged.items || []
    }),
    onExportPdf: () => api.exportTablePdf({
      title: 'LUẬT ĐỊNH TUYẾN ĐA KÊNH & AUTO-FALLBACK',
      subtitle: `Tổng ${paged.totalCount} luật đang cấu hình`,
      fileName: 'routing-rules.pdf',
      columns: [
        { header: 'Mã luật', key: 'code', width: 15 },
        { header: 'Tên luật', key: 'name', width: 24 },
        { header: 'Sự kiện', key: 'eventType', width: 14 },
        { header: 'Chuỗi Fallback', key: 'fallbackChain', width: 24 },
        { header: 'MaxRetry', key: 'maxRetries', width: 10 }
      ],
      rows: paged.items || []
    })
  }, [paged.items, paged.totalCount])

  const save = async () => {
    try {
      const r = await api.saveRoutingRule({
        ...edit,
        priority: Number(edit.priority),
        primaryChannel: Number(edit.primaryChannel),
        maxRetries: Number(edit.maxRetries),
        costPerPrimaryVnd: Number(edit.costPerPrimaryVnd),
        costPerFallbackVnd: Number(edit.costPerFallbackVnd)
      })
      setMsg({ ok: true, text: r.data.msg })
      setEdit(null)
      load()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const remove = async (e, r) => {
    e.stopPropagation()
    if (!confirm(`Xóa luật định tuyến ${r.code}?`)) return
    try {
      const res = await api.deleteRoutingRule(r.id)
      setMsg({ ok: true, text: res.data.msg })
      load()
    } catch (ex) { setMsg({ ok: false, text: ex.message }) }
  }

  return (
    <>
      <Flash msg={msg} />
      <div className="card">
        <div className="card-header">
          <div>
            <h1 className="card-title">Luật Định tuyến Đa kênh & Auto-Fallback (ZNS → SMS → Email)</h1>
            <div className="muted">Tự động điều hướng kênh dự phòng khi kênh chính lỗi (-124 Zalo, Timeout, 410 Push)</div>
          </div>
          <div className="row" style={{ gap: 8 }}>
            <button type="button" className="btn sm" onClick={() => setEdit({ id: 0, code: '', name: '', eventType: 'COD_CONFIRM', priority: 1, primaryChannel: 2, fallbackChain: 'Zalo -> SMS -> Email', fallbackTemplateCode: '', maxRetries: 2, costPerPrimaryVnd: 220, costPerFallbackVnd: 750, active: true })}>
              <Icon name="plus" size={14} /> Thêm luật định tuyến
            </button>
          </div>
        </div>

        <div className="filter-bar">
          <div className="f-item">
            <label>Tìm kiếm luật / sự kiện / chuỗi fallback</label>
            <input placeholder="VD: COD_CONFIRM, OTP, Zalo -> SMS..." value={q} onChange={e => { setQ(e.target.value); setPage(1) }} />
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <colgroup>
              <col style={{ width: 145 }} />
              <col />
              <col style={{ width: 120 }} />
              <col style={{ width: 95 }} />
              <col style={{ width: 195 }} />
              <col style={{ width: 70 }} />
              <col style={{ width: 120 }} />
              <col style={{ width: 92 }} />
              <col style={{ width: 52 }} />
            </colgroup>
            <thead>
              <tr><th>Mã luật</th><th>Tên luật</th><th>Event Type</th><th>Chính</th><th>Chuỗi Fallback</th><th className="right">Retry</th><th className="right">Giá Chính/FB</th><th>Trạng thái</th><th></th></tr>
            </thead>
            <tbody>
              {(paged.items || []).map(r => (
                <tr key={r.id} className="clickable" onClick={() => setEdit({ ...r })}>
                  <td className="mono" style={{ fontWeight: 600 }}>{r.code}</td>
                  <td><span className="cell-ellipsis" title={r.name}><strong>{r.name}</strong></span></td>
                  <td className="mono">{r.eventType}</td>
                  <td><span className="badge primary">{r.primaryChannelText}</span></td>
                  <td><span className="cell-ellipsis mono" title={r.fallbackChain}>{r.fallbackChain}</span></td>
                  <td className="right tnum">{r.maxRetries}</td>
                  <td className="right tnum">{fmtVnd(r.costPerPrimaryVnd)} / {fmtVnd(r.costPerFallbackVnd)}</td>
                  <td>{r.active ? <Badge text="Hoạt động" css="success" /> : <Badge text="Tắt" css="secondary" />}</td>
                  <td className="right">
                    <button type="button" className="btn gray xs" title="Xóa" onClick={e => remove(e, r)}><Icon name="trash" size={12} /></button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <Pager page={paged.page} pageSize={paged.pageSize} totalCount={paged.totalCount} totalPages={paged.totalPages} onPage={setPage} onPageSize={s => { setPageSize(s); setPage(1) }} />
      </div>

      {edit && (
        <Modal title={edit.id ? `Sửa luật ${edit.code}` : 'Thêm luật định tuyến mới'} onClose={() => setEdit(null)}
          footer={<button type="button" className="btn sm" onClick={save}>Lưu luật định tuyến</button>}>
          <div className="form-grid">
            <Field label="Mã luật"><input className="mono" value={edit.code} onChange={e => setEdit({ ...edit, code: e.target.value })} placeholder="ROUTE-COD-ZNS" /></Field>
            <Field label="Tên luật *"><input value={edit.name} onChange={e => setEdit({ ...edit, name: e.target.value })} /></Field>
            <Field label="Event Type *"><input className="mono" value={edit.eventType} onChange={e => setEdit({ ...edit, eventType: e.target.value })} placeholder="COD_CONFIRM / OTP / *" /></Field>
            <Field label="Độ ưu tiên (số nhỏ ưu tiên cao)"><input type="number" value={edit.priority} onChange={e => setEdit({ ...edit, priority: e.target.value })} /></Field>
            <Field label="Kênh chính">
              <select value={edit.primaryChannel} onChange={e => setEdit({ ...edit, primaryChannel: e.target.value })}>
                {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
              </select>
            </Field>
            <Field label="Max Retries trước DLQ"><input type="number" min={1} max={10} value={edit.maxRetries} onChange={e => setEdit({ ...edit, maxRetries: e.target.value })} /></Field>
            <Field label="Cước kênh chính (VNĐ)"><input type="number" value={edit.costPerPrimaryVnd} onChange={e => setEdit({ ...edit, costPerPrimaryVnd: e.target.value })} /></Field>
            <Field label="Cước kênh Fallback (VNĐ)"><input type="number" value={edit.costPerFallbackVnd} onChange={e => setEdit({ ...edit, costPerFallbackVnd: e.target.value })} /></Field>
          </div>
          <div style={{ marginTop: 10 }}>
            <Field label="Chuỗi Fallback (ngăn cách ->)"><input className="mono" value={edit.fallbackChain} onChange={e => setEdit({ ...edit, fallbackChain: e.target.value })} placeholder="Zalo -> SMS -> Email" /></Field>
          </div>
          <div style={{ marginTop: 10 }}>
            <Field label="Mã mẫu dự phòng (tùy chọn)"><input className="mono" value={edit.fallbackTemplateCode || ''} onChange={e => setEdit({ ...edit, fallbackTemplateCode: e.target.value })} placeholder="VD: SMS_VIETQR_PAID" /></Field>
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 12 }}>
            <input type="checkbox" checked={edit.active} onChange={e => setEdit({ ...edit, active: e.target.checked })} />
            <span>Kích hoạt luật này</span>
          </label>
        </Modal>
      )}
    </>
  )
}
