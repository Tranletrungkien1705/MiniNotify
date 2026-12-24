import React, { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api, CHANNELS, fmtDateTime, fmtVnd } from '../api'
import { Badge, Field, Flash, Icon, Modal, Pager } from '../components/Ui'
import { useVinaPageExport } from '../vinacore-ui/index.js'

export function Send() {
  const [searchParams] = useSearchParams()
  const [tab, setTab] = useState(searchParams.get('mode') === 'batch' ? 'batch' : searchParams.get('tpl') ? 'tpl' : 'smart')
  const [smart, setSmart] = useState({
    eventType: 'COD_CONFIRM',
    templateCode: 'ZNS_COD_CONFIRM',
    preferredChannel: 2,
    phone: '',
    email: '',
    subject: 'Xác nhận đơn COD DH-2604-2099',
    body: 'Chào Anh Nam, đơn hàng DH-2604-2099 trị giá 1.450.000đ (COD) đang chờ xuất kho.',
    dataText: '{"name":"Anh Nam","orderCode":"DH-2604-2099","codAmount":"1.450.000"}',
    simulatePrimaryFail: false,
    simulatedErrorCode: '-124'
  })
  const [smartRes, setSmartRes] = useState(null)
  const [d, setD] = useState({ channel: 0, to: '', subject: '', body: '' })
  const [t, setT] = useState({ code: searchParams.get('tpl') || 'INV_ISSUED', to: '', dataText: '' })
  const [b, setB] = useState({ channel: 0, templateCode: '', recipientsText: '', subject: '', body: '', dataText: '' })
  const [msg, setMsg] = useState(null)

  const sendSmart = async () => {
    try {
      setMsg(null)
      const data = JSON.parse(smart.dataText || '{}')
      const r = await api.sendSmart({
        eventType: smart.eventType,
        templateCode: smart.templateCode || null,
        preferredChannel: Number(smart.preferredChannel),
        to: smart.phone,
        targets: { zalo: smart.phone, sms: smart.phone, email: smart.email },
        subject: smart.subject,
        body: smart.body,
        data,
        simulatePrimaryFail: smart.simulatePrimaryFail,
        simulatedErrorCode: smart.simulatedErrorCode
      })
      setSmartRes(r.data)
      setMsg({ ok: true, text: r.data.msg })
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const sendDirect = async () => {
    try { const r = await api.send({ ...d, channel: Number(d.channel) }); setMsg({ ok: true, text: `Tin #${r.data.id}: ${r.data.msg}` }) }
    catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const sendTpl = async () => {
    try { const data = JSON.parse(t.dataText || '{}'); const r = await api.sendTemplate({ code: t.code, to: t.to, data }); setMsg({ ok: true, text: `Tin #${r.data.id}: ${r.data.msg}` }) }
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

  const buildSendExport = () => {
    if (tab === 'smart') {
      const rows = (smartRes?.attempts || []).length > 0
        ? smartRes.attempts
        : [{
            channel: CHANNELS[Number(smart.preferredChannel)] || 'Zalo',
            provider: 'SmartRouting',
            toAddress: smart.phone || smart.email,
            status: 'Cấu hình chờ gửi',
            code: smart.eventType,
            detail: smart.body,
            costVnd: 220
          }]
      return {
        title: `Điều phối Smart Routing (${smart.eventType})`,
        fileName: 'smart-routing-gui-tin',
        columns: [
          { header: 'Kênh', key: 'channel', width: 12 },
          { header: 'Nhà cung cấp', key: 'provider', width: 16 },
          { header: 'Người nhận', key: 'toAddress', width: 22 },
          { header: 'Trạng thái', key: 'status', width: 16 },
          { header: 'Mã / Event', key: 'code', width: 16 },
          { header: 'Chi tiết / Nội dung', key: 'detail', width: 42 },
          { header: 'Cước (VNĐ)', key: 'costVnd', width: 14 }
        ],
        rows
      }
    }
    if (tab === 'direct') {
      return {
        title: 'Bản nháp Gửi thông báo trực tiếp',
        fileName: 'gui-tin-truc-tiep',
        columns: [
          { header: 'Kênh', key: 'channel', width: 12 },
          { header: 'Người nhận', key: 'to', width: 26 },
          { header: 'Tiêu đề', key: 'subject', width: 28 },
          { header: 'Nội dung', key: 'body', width: 44 }
        ],
        rows: [{ channel: CHANNELS[Number(d.channel)] || 'Email', to: d.to || '—', subject: d.subject || '—', body: d.body || '—' }]
      }
    }
    if (tab === 'tpl') {
      return {
        title: `Gửi thông báo theo mẫu (${t.code})`,
        fileName: 'gui-tin-theo-mau',
        columns: [
          { header: 'Mã mẫu', key: 'code', width: 20 },
          { header: 'Người nhận', key: 'to', width: 26 },
          { header: 'Dữ liệu biến JSON', key: 'dataText', width: 46 }
        ],
        rows: [{ code: t.code, to: t.to || '—', dataText: t.dataText }]
      }
    }
    const recipients = b.recipientsText.split(/[\n,;]+/).map(x => x.trim()).filter(Boolean)
    return {
      title: 'Danh sách Gửi hàng loạt (Audience Batch)',
      fileName: 'gui-tin-hang-loat-batch',
      columns: [
        { header: 'STT', key: 'idx', width: 8 },
        { header: 'Kênh', key: 'channel', width: 12 },
        { header: 'Mã mẫu', key: 'templateCode', width: 18 },
        { header: 'Người nhận', key: 'recipient', width: 28 },
        { header: 'Tiêu đề', key: 'subject', width: 28 }
      ],
      rows: recipients.map((r, i) => ({
        idx: i + 1,
        channel: CHANNELS[Number(b.channel)] || 'Email',
        templateCode: b.templateCode || 'Trực tiếp',
        recipient: r,
        subject: b.subject || '—'
      }))
    }
  }

  useVinaPageExport({
    title: 'Gửi Smart Routing & Batch',
    onExportExcel: () => {
      const spec = buildSendExport()
      return api.exportTableXlsx({ ...spec, sheetName: 'GuiThongBao', fileName: `${spec.fileName}.xlsx` })
    },
    onExportPdf: () => {
      const spec = buildSendExport()
      return api.exportTablePdf({ ...spec, title: spec.title.toUpperCase(), fileName: `${spec.fileName}.pdf` })
    }
  }, [tab, smart, smartRes, d, t, b])

  return (
    <>
      <div className="tabs">
        <button type="button" className={`tab-btn ${tab === 'smart' ? 'active' : ''}`} onClick={() => setTab('smart')}>Smart Routing & Fallback (ZNS → SMS → Email)</button>
        <button type="button" className={`tab-btn ${tab === 'direct' ? 'active' : ''}`} onClick={() => setTab('direct')}>Gửi trực tiếp / Webhook</button>
        <button type="button" className={`tab-btn ${tab === 'tpl' ? 'active' : ''}`} onClick={() => setTab('tpl')}>Gửi theo mẫu</button>
        <button type="button" className={`tab-btn ${tab === 'batch' ? 'active' : ''}`} onClick={() => setTab('batch')}>Gửi hàng loạt (Audience)</button>
      </div>
      <Flash msg={msg} />

      {tab === 'smart' && (
        <div className="card">
          <div className="card-header">
            <div>
              <h1 className="card-title">Điều phối Thông minh & Auto-Fallback (ZNS → SMS → Email)</h1>
              <div className="muted">Tự động tra Routing Rule theo EventType; nếu kênh chính lỗi (-124 Zalo, Timeout) lập tức chuyển sang SMS hoặc Email</div>
            </div>
          </div>
          <div className="form-grid" style={{ marginBottom: 10 }}>
            <Field label="Event Type (khớp Routing Rule)">
              <input className="mono" value={smart.eventType} onChange={e => setSmart({ ...smart, eventType: e.target.value })} placeholder="COD_CONFIRM / OTP / VAT_INVOICE" />
            </Field>
            <Field label="Mã mẫu chính (tùy chọn)">
              <input className="mono" value={smart.templateCode} onChange={e => setSmart({ ...smart, templateCode: e.target.value })} />
            </Field>
            <Field label="Kênh ưu tiên (nếu chưa có rule)">
              <select value={smart.preferredChannel} onChange={e => setSmart({ ...smart, preferredChannel: e.target.value })}>
                {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
              </select>
            </Field>
            <Field label="SĐT nhận ZNS / SMS *">
              <input className="mono" value={smart.phone} onChange={e => setSmart({ ...smart, phone: e.target.value })} />
            </Field>
            <Field label="Email dự phòng">
              <input className="mono" value={smart.email} onChange={e => setSmart({ ...smart, email: e.target.value })} />
            </Field>
          </div>
          <Field label="Tiêu đề"><input value={smart.subject} onChange={e => setSmart({ ...smart, subject: e.target.value })} /></Field>
          <div style={{ marginTop: 10 }}><Field label="Nội dung dự phòng"><textarea rows={2} value={smart.body} onChange={e => setSmart({ ...smart, body: e.target.value })} /></Field></div>
          <div style={{ marginTop: 10 }}><Field label="Biến JSON"><textarea rows={2} className="mono" value={smart.dataText} onChange={e => setSmart({ ...smart, dataText: e.target.value })} /></Field></div>

          <div className="row" style={{ marginTop: 12, justifyContent: 'space-between', background: 'var(--surface-subtle)', padding: '10px 14px', borderRadius: 8, border: '1px solid var(--border)' }}>
            <label style={{ display: 'flex', alignItems: 'center', gap: 8, margin: 0, cursor: 'pointer' }}>
              <input type="checkbox" checked={smart.simulatePrimaryFail} onChange={e => setSmart({ ...smart, simulatePrimaryFail: e.target.checked })} />
              <span>Giả lập kênh chính lỗi ({smart.simulatedErrorCode}) để kiểm chứng Auto-Fallback ZNS → SMS</span>
            </label>
            <div className="row" style={{ gap: 8 }}>
              {smart.simulatePrimaryFail && (
                <input style={{ width: 90 }} className="mono" value={smart.simulatedErrorCode} onChange={e => setSmart({ ...smart, simulatedErrorCode: e.target.value })} title="Mã lỗi giả lập" />
              )}
              <button type="button" className="btn sm" onClick={sendSmart}><Icon name="route" size={14} /> Chạy Smart Routing</button>
            </div>
          </div>

          {smartRes && (
            <div style={{ marginTop: 14 }}>
              <div className="section-h">Kết quả Chuỗi Điều phối ({smartRes.ruleCode || 'Default Chain'} · Cước {fmtVnd(smartRes.totalCostVnd)})</div>
              <div className="timeline">
                {(smartRes.attempts || []).map((a, i) => (
                  <div key={i} className="tl-item">
                    <div className="tl-dot" style={{ background: a.status === 'Failed' ? 'var(--err)' : a.code === 'SIM' ? 'var(--warn)' : 'var(--ok)' }} />
                    <div className="row" style={{ justifyContent: 'space-between' }}>
                      <strong>Bước #{i + 1}: {a.channel} ({a.provider}) → <span className="mono">{a.toAddress}</span></strong>
                      <Badge text={a.code === 'SIM' ? 'Chỉ lưu, chưa gửi' : `${a.status} (${a.code})`} css={a.status === 'Failed' ? 'danger' : a.code === 'SIM' ? 'warning' : 'success'} />
                    </div>
                    <div className="muted">{a.detail} · Cước: {fmtVnd(a.costVnd)}</div>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      )}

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
            <Field label="Mã mẫu *"><input className="mono" value={t.code} onChange={e => setT({ ...t, code: e.target.value })} /></Field>
            <Field label="Người nhận *"><input value={t.to} onChange={e => setT({ ...t, to: e.target.value })} placeholder="VD: kh@dongdo.vn" /></Field>
          </div>
          <Field label="Dữ liệu biến JSON"><textarea rows={4} className="mono" value={t.dataText} onChange={e => setT({ ...t, dataText: e.target.value })} /></Field>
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
            <Field label="Mã mẫu (bỏ trống để gửi trực tiếp)"><input className="mono" value={b.templateCode} onChange={e => setB({ ...b, templateCode: e.target.value })} /></Field>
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

export function Orgs({ onSwitched }) {
  const [paged, setPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [edit, setEdit] = useState(null)
  const [msg, setMsg] = useState(null)
  const [revealedKey, setRevealedKey] = useState('')

  const load = async () => {
    try {
      const r = await api.orgs({ q: q.trim() || null, page, pageSize })
      setPaged(r.data)
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  useEffect(() => { load() }, [q, page, pageSize])

  useVinaPageExport({
    title: 'Quản trị Tổ chức & Khóa kết nối',
    onExportExcel: () => api.exportTableXlsx({
      title: 'Danh sách Tổ chức / Khách hàng',
      sheetName: 'ToChuc',
      fileName: 'to-chuc-orgs.xlsx',
      columns: [
        { header: 'Mã Org', key: 'code', width: 16 },
        { header: 'Tên tổ chức', key: 'name', width: 28 },
        { header: 'MST', key: 'taxCode', width: 15 },
        { header: 'Gói', key: 'planTier', width: 14 },
        { header: 'Số dư ví (VNĐ)', key: 'creditBalanceVnd', width: 18 },
        { header: 'API Key', key: 'apiKeyMasked', width: 20 }
      ],
      rows: paged.items || []
    }),
    onExportPdf: () => api.exportTablePdf({
      title: 'DANH MỤC TỔ CHỨC & API KEYS',
      subtitle: `Tổng ${paged.totalCount} tổ chức`,
      fileName: 'to-chuc-orgs.pdf',
      columns: [
        { header: 'Mã Org', key: 'code', width: 14 },
        { header: 'Tên tổ chức', key: 'name', width: 26 },
        { header: 'Gói', key: 'planTier', width: 12 },
        { header: 'API Key', key: 'apiKeyMasked', width: 18 },
        { header: 'Số dư ví', key: 'creditBalanceVnd', width: 14 }
      ],
      rows: paged.items || []
    })
  }, [paged.items, paged.totalCount])

  const save = async () => {
    try {
      const payload = {
        ...edit,
        rateLimitPerSec: Number(edit.rateLimitPerSec || 50),
        creditBalanceVnd: Number(edit.creditBalanceVnd || 0)
      }
      const r = edit.id
        ? await api.updateOrg(edit.id, payload)
        : await api.createOrg(payload)
      setMsg({ ok: true, text: r.data.msg })
      if (r.data.apiKey) setRevealedKey(r.data.apiKey)
      setEdit(null)
      load()
      if (onSwitched) onSwitched()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const switchOrg = async (id) => {
    try {
      await api.switchOrg(id)
      window.location.reload()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const rotateKey = async (o) => {
    if (!confirm(`Xoay vòng API Key mới cho ${o.name}? Key cũ sẽ ngừng hiệu lực.`)) return
    try {
      const r = await api.rotateOrgKey(o.id)
      setMsg({ ok: true, text: r.data.msg })
      setRevealedKey(r.data.apiKey)
      load()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const remove = async (o) => {
    if (!confirm(`Xóa tổ chức ${o.name}?`)) return
    try {
      const r = await api.deleteOrg(o.id)
      setMsg({ ok: true, text: r.data.msg })
      load()
      if (onSwitched) onSwitched()
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  return (
    <>
      <Flash msg={msg} />
      {revealedKey && (
        <div className="flash ok" style={{ justifyContent: 'space-between' }}>
          <span>API Key mới (chỉ hiện 1 lần): <strong className="mono">{revealedKey}</strong></span>
          <button type="button" className="btn gray xs" onClick={() => setRevealedKey('')}>Ẩn</button>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <div>
            <h1 className="card-title">Quản trị Tổ chức / Khách hàng & Khóa kết nối</h1>
            <div className="muted">Tách riêng dữ liệu mẫu tin, luật định tuyến và nhật ký theo từng tổ chức</div>
          </div>
          <div className="row" style={{ gap: 8 }}>
            <button type="button" className="btn sm" onClick={() => setEdit({ id: null, code: '', name: '', taxCode: '', legalName: '', representative: '', address: '', networkGroup: '', planTier: 'Business', rateLimitPerSec: 60, creditBalanceVnd: 10000000, webhookCallbackUrl: '', isActive: true })}>
              <Icon name="plus" size={14} /> Thêm tổ chức
            </button>
          </div>
        </div>

        <div className="filter-bar">
          <div className="f-item">
            <label>Tìm tổ chức / mã / MST</label>
            <input placeholder="Nhập tên, mã Org hoặc MST..." value={q} onChange={e => { setQ(e.target.value); setPage(1) }} />
          </div>
        </div>

        <div className="table-wrap">
          <table>
            <colgroup>
              <col style={{ width: 130 }} />
              <col />
              <col style={{ width: 110 }} />
              <col style={{ width: 105 }} />
              <col style={{ width: 130 }} />
              <col style={{ width: 145 }} />
              <col style={{ width: 110 }} />
              <col style={{ width: 235 }} />
            </colgroup>
            <thead>
              <tr><th>Mã</th><th>Tên tổ chức</th><th>MST</th><th>Gói</th><th className="right">Ví tín dụng</th><th>API Key</th><th>Trạng thái</th><th className="right">Thao tác</th></tr>
            </thead>
            <tbody>
              {(paged.items || []).map(o => (
                <tr key={o.id}>
                  <td className="mono" style={{ fontWeight: 600 }}>{o.code || '—'}</td>
                  <td>
                    <span className="cell-ellipsis" title={o.name}>
                      <strong>{o.name}</strong> {o.current && <span className="badge primary" style={{ marginLeft: 4 }}>Đang chọn</span>}
                    </span>
                  </td>
                  <td className="mono muted">{o.taxCode || '—'}</td>
                  <td><span className="pill">{o.planTier}</span></td>
                  <td className="right tnum"><strong>{fmtVnd(o.creditBalanceVnd)}</strong></td>
                  <td className="mono muted">{o.apiKeyMasked}</td>
                  <td>{o.isActive ? <Badge text="Hoạt động" css="success" /> : <Badge text="Tạm khóa" css="secondary" />}</td>
                  <td className="right">
                    <div className="row" style={{ justifyContent: 'flex-end', gap: 5 }}>
                      {!o.current && o.isActive && <button type="button" className="btn xs" onClick={() => switchOrg(o.id)}>Chuyển</button>}
                      <button type="button" className="btn ghost xs" onClick={() => setEdit({ ...o })}>Sửa</button>
                      <button type="button" className="btn gray xs" onClick={() => rotateKey(o)}>Xoay Key</button>
                      {!o.current && <button type="button" className="btn gray xs" title="Xóa" onClick={() => remove(o)}><Icon name="trash" size={12} /></button>}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <Pager page={paged.page} pageSize={paged.pageSize} totalCount={paged.totalCount} totalPages={paged.totalPages} onPage={setPage} onPageSize={s => { setPageSize(s); setPage(1) }} />
      </div>

      {edit && (
        <Modal title={edit.id ? `Sửa tổ chức ${edit.name}` : 'Tạo tổ chức mới'} onClose={() => setEdit(null)}
          footer={<button type="button" className="btn sm" onClick={save}>Lưu tổ chức</button>}>
          <div className="form-grid">
            <Field label="Mã tổ chức"><input className="mono" value={edit.code || ''} onChange={e => setEdit({ ...edit, code: e.target.value })} placeholder="VNC-BRANCH" /></Field>
            <Field label="Tên tổ chức *"><input value={edit.name || ''} onChange={e => setEdit({ ...edit, name: e.target.value })} /></Field>
            <Field label="Mã số thuế"><input className="mono" value={edit.taxCode || ''} onChange={e => setEdit({ ...edit, taxCode: e.target.value })} /></Field>
            <Field label="Tên pháp nhân"><input value={edit.legalName || ''} onChange={e => setEdit({ ...edit, legalName: e.target.value })} /></Field>
            <Field label="Người đại diện"><input value={edit.representative || ''} onChange={e => setEdit({ ...edit, representative: e.target.value })} /></Field>
            <Field label="Địa chỉ"><input value={edit.address || ''} onChange={e => setEdit({ ...edit, address: e.target.value })} /></Field>
            <Field label="Mạng lưới / Nhóm"><input value={edit.networkGroup || ''} onChange={e => setEdit({ ...edit, networkGroup: e.target.value })} /></Field>
            <Field label="Gói cước">
              <select value={edit.planTier || 'Business'} onChange={e => setEdit({ ...edit, planTier: e.target.value })}>
                <option value="Starter">Starter</option>
                <option value="Business">Business</option>
                <option value="Enterprise">Enterprise</option>
              </select>
            </Field>
            <Field label="Giới hạn TPS"><input type="number" value={edit.rateLimitPerSec ?? 50} onChange={e => setEdit({ ...edit, rateLimitPerSec: e.target.value })} /></Field>
            <Field label="Số dư ví (VNĐ)"><input type="number" value={edit.creditBalanceVnd ?? 0} onChange={e => setEdit({ ...edit, creditBalanceVnd: e.target.value })} /></Field>
          </div>
          <div style={{ marginTop: 10 }}>
            <Field label="Webhook Callback URL"><input className="mono" value={edit.webhookCallbackUrl || ''} onChange={e => setEdit({ ...edit, webhookCallbackUrl: e.target.value })} placeholder="https://oms.company.vn/notify-hook" /></Field>
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 12 }}>
            <input type="checkbox" checked={edit.isActive !== false} onChange={e => setEdit({ ...edit, isActive: e.target.checked })} />
            <span>Tổ chức đang hoạt động</span>
          </label>
        </Modal>
      )}
    </>
  )
}
