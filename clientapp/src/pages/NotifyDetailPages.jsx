import React, { useCallback, useEffect, useMemo, useState } from 'react'
import { SuitePendingStage } from '../components/suiteMotion.jsx'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api, CAMPAIGN_STATUS, canRunCampaign, CHANNELS, fmtDateTime, fmtVnd, localInput, NSTATUS, uploadMedia } from '../api'
import { Badge, Field, Flash, Icon, Modal } from '../components/Ui'
import { useVinaPageExport } from '../vinacore-ui/index.js'

function splitMediaList(raw = '') {
  const s = String(raw || '').trim()
  if (!s) return []
  return s.split(/(?:\r?\n|;\s*(?=https?:|data:|\/)|,\s*(?=https?:|data:|\/))/i).map(x => x.trim()).filter(Boolean)
}

function isVideoMediaSrc(src = '') {
  const s = String(src || '').trim()
  return /^data:video\//i.test(s) || /\.(mp4|webm|mov|m4v)(\?|$)/i.test(s)
}

function isPdfMediaSrc(src = '') {
  const s = String(src || '').trim()
  return /^data:application\/pdf/i.test(s) || /\.pdf(\?|$)/i.test(s)
}

// Tệp cũ từng chỉ nằm trong trình duyệt này; đọc lại để lần lưu kế tiếp đưa lên máy chủ.
function getTplMedia(key) {
  if (!key) return ''
  try { return localStorage.getItem(`mininotify_tpl_media_${String(key).toUpperCase()}`) || '' } catch { return '' }
}


async function storeInlineMedia(raw) {
  const out = []
  for (const src of splitMediaList(raw)) {
    if (!src.startsWith('data:')) { out.push(src); continue }
    const blob = await (await fetch(src)).blob()
    out.push(await uploadMedia(new File([blob], `dinh-kem.${blob.type.split('/')[1]?.replace('jpeg', 'jpg').replace('svg+xml', 'svg') || 'png'}`, { type: blob.type })))
  }
  return out.join('\n')
}

const EMPTY_TEMPLATE = {
  id: 0,
  code: '',
  name: '',
  channel: 2, // Zalo
  category: 'Transactional',
  subject: '',
  body: 'Xin chào {{customer_name}}, đơn hàng {{order_code}} đã xác nhận thành công. Tổng thanh toán: {{amount}}.',
  externalTemplateId: '',
  sampleDataJson: '{"customer_name":"Nguyễn Minh Anh","order_code":"DH-2026-0891","amount":"1.450.000đ"}',
  active: true
}

function interpolateLocal(str, vars) {
  if (!str) return ''
  return String(str).replace(/\{\{\s*(\w+)\s*\}\}/g, (_, k) =>
    vars && vars[k] !== undefined && vars[k] !== '' ? String(vars[k]) : `{{${k}}}`
  )
}

function ChannelMockupPreview({ channelIdx, code, subject, body, externalTemplateId, mediaUrls = '' }) {
  const ch = CHANNELS[Number(channelIdx)] || 'Zalo'
  const mediaList = splitMediaList(mediaUrls)
  const renderRichMedia = () => mediaList.length > 0 ? (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 6, marginTop: 8 }}>
      {mediaList.map((src, i) =>
        isVideoMediaSrc(src) ? (
          <video key={i} src={src} controls preload="metadata" style={{ width: '100%', maxHeight: 170, borderRadius: 8, background: '#0f172a' }} />
        ) : isPdfMediaSrc(src) ? (
          <a key={i} href={src} target="_blank" rel="noreferrer" className="btn ghost xs">Tài liệu PDF #{i + 1} ↗</a>
        ) : (
          <img key={i} src={src} alt={`Media mẫu ${i + 1}`} style={{ width: '100%', maxHeight: 150, objectFit: 'cover', borderRadius: 8, border: '1px solid #e2e8f0' }} />
        )
      )}
    </div>
  ) : null
  if (ch === 'Zalo') {
    return (
      <div style={{ border: '1px solid #bfdbfe', borderRadius: 14, overflow: 'hidden', background: '#eff6ff' }}>
        <div style={{ background: '#0068ff', color: '#fff', padding: '10px 14px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <div style={{ fontWeight: 700, fontSize: 13 }}>Zalo Official Account · ZNS</div>
          <span style={{ fontSize: 11, opacity: 0.9 }} className="mono">{externalTemplateId || code || 'ZNS-TEMPLATE'}</span>
        </div>
        <div style={{ padding: 14 }}>
          <div style={{ background: '#fff', borderRadius: 12, padding: 14, boxShadow: '0 2px 6px rgba(15,23,42,0.06)' }}>
            {subject ? <div style={{ fontWeight: 800, fontSize: 14, color: '#0f172a', marginBottom: 8 }}>{subject}</div> : null}
            <div style={{ whiteSpace: 'pre-wrap', fontSize: 13, lineHeight: 1.55, color: '#1e293b' }}>{body || '(Chưa nhập nội dung)'}</div>
            {renderRichMedia()}
            <div style={{ marginTop: 12, paddingTop: 10, borderTop: '1px solid #e2e8f0', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
              <span style={{ fontSize: 11, color: '#64748b' }}>VinaCore OA · Xác thực ZNS</span>
              <span style={{ fontSize: 12, fontWeight: 700, color: '#0068ff' }}>Xem chi tiết ›</span>
            </div>
          </div>
        </div>
      </div>
    )
  }

  if (ch === 'SMS') {
    return (
      <div style={{ border: '1px solid #cbd5e1', borderRadius: 18, padding: 14, background: '#f8fafc', maxWidth: 380 }}>
        <div style={{ textAlign: 'center', fontSize: 11.5, fontWeight: 700, color: '#475569', marginBottom: 10 }}>
          SMS Brandname · {externalTemplateId || 'VINACORE'}
        </div>
        <div style={{ background: '#e2e8f0', borderRadius: '14px 14px 14px 4px', padding: '10px 13px', fontSize: 13, lineHeight: 1.5, color: '#0f172a', whiteSpace: 'pre-wrap' }}>
          {body || '(Chưa nhập nội dung SMS)'}
        </div>
        <div style={{ fontSize: 11, color: '#64748b', marginTop: 6 }}>Vừa xong · Viettel / VNPT / MobiFone</div>
      </div>
    )
  }

  if (ch === 'Email') {
    return (
      <div style={{ border: '1px solid #cbd5e1', borderRadius: 10, overflow: 'hidden', background: '#fff' }}>
        <div style={{ background: '#f8fafc', borderBottom: '1px solid #e2e8f0', padding: '10px 14px', fontSize: 12 }}>
          <div><strong>Từ:</strong> VinaCore Notify &lt;no-reply@vinacore.vn&gt;</div>
          <div style={{ marginTop: 3 }}><strong>Tiêu đề:</strong> {subject || '(Chưa có tiêu đề Email)'}</div>
        </div>
        <div style={{ padding: 14, whiteSpace: 'pre-wrap', fontSize: 13, lineHeight: 1.6, color: '#1e293b' }}>
          {body || '(Chưa nhập nội dung Email)'}
        </div>
      </div>
    )
  }

  if (ch === 'Push') {
    return (
      <div style={{ border: '1px solid #cbd5e1', borderRadius: 14, padding: 12, background: '#0f172a', color: '#f8fafc', maxWidth: 380 }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 11, color: '#94a3b8', marginBottom: 6 }}>
          <span>VinaCore Mobile App · Push</span>
          <span>Bây giờ</span>
        </div>
        <div style={{ fontWeight: 700, fontSize: 13.5, marginBottom: 4 }}>{subject || 'Thông báo mới'}</div>
        <div style={{ fontSize: 12.5, color: '#e2e8f0', whiteSpace: 'pre-wrap', lineHeight: 1.45 }}>{body || '(Chưa nhập nội dung Push)'}</div>
      </div>
    )
  }

  return (
    <pre style={{ margin: 0, padding: 12, borderRadius: 8, background: '#0f172a', color: '#e2e8f0', fontSize: 12, overflowX: 'auto' }}>
      {JSON.stringify({ event: subject || code || 'notify.event', channel: ch, message: body }, null, 2)}
    </pre>
  )
}

// ============================================================================
// 1. TEMPLATE DETAIL PAGE (/templates/new & /templates/:id)
// ============================================================================
export function TemplateDetailPage() {
  const { id } = useParams()
  const isNew = !id || id === 'new'
  const nav = useNavigate()

  const [tab, setTab] = useState('editor')
  const [loading, setLoading] = useState(!isNew)
  const [saving, setSaving] = useState(false)
  const [f, setF] = useState(EMPTY_TEMPLATE)
  const [versions, setVersions] = useState([])
  const [varValues, setVarValues] = useState(() => {
    try { return JSON.parse(EMPTY_TEMPLATE.sampleDataJson) } catch { return {} }
  })
  const [previewRes, setPreviewRes] = useState(null)
  const [mediaUrls, setMediaUrls] = useState('')
  const [uploading, setUploading] = useState(false)
  const [msg, setMsg] = useState(null)

  const loadTemplate = useCallback(async () => {
    if (isNew) {
      setF(EMPTY_TEMPLATE)
      setMediaUrls('')
      setVersions([])
      setLoading(false)
      return
    }
    setLoading(true)
    try {
      const r = await api.templates()
      const items = r.data?.items || r.data || []
      const found = items.find((x) => String(x.id) === String(id) || String(x.code).toLowerCase() === String(id).toLowerCase())
      if (!found) {
        setMsg({ ok: false, text: `Không tìm thấy mẫu thông báo #${id}.` })
        setLoading(false)
        return
      }
      setF({ ...found })
      setMediaUrls(found.mediaUrls ?? getTplMedia(found.code || found.id))
      try { setVarValues(JSON.parse(found.sampleDataJson || '{}')) } catch { setVarValues({}) }
      const vr = await api.templateVersions(found.id).catch(() => ({ data: [] }))
      setVersions(vr.data || [])
    } catch (e) {
      setMsg({ ok: false, text: e.message })
    } finally {
      setLoading(false)
    }
  }, [id, isNew])

  useEffect(() => { loadTemplate() }, [loadTemplate])

  const up = (k, v) => setF((prev) => ({ ...prev, [k]: v }))

  const vars = useMemo(
    () => Array.from(new Set([...((f.subject || '') + ' ' + (f.body || '')).matchAll(/\{\{\s*(\w+)\s*\}\}/g)].map((m) => m[1]))),
    [f.subject, f.body]
  )

  const runPreview = useCallback(async () => {
    try {
      const r = await api.previewTemplate(f.id || 0, {
        id: f.id || 0,
        channel: Number(f.channel),
        subject: f.subject,
        body: f.body,
        data: varValues
      })
      setPreviewRes(r.data)
    } catch (e) {
      // Fallback local rendering if server preview unavailable while typing
      console.debug('Server preview fallback:', e?.message)
    }
  }, [f.id, f.channel, f.subject, f.body, varValues])

  useEffect(() => {
    const t = setTimeout(() => { runPreview() }, 220)
    return () => clearTimeout(t)
  }, [runPreview])

  useVinaPageExport({
    title: f.id ? `Mẫu ${f.code} (v${f.version || 1})` : 'Soạn Mẫu thông báo mới',
    onExportExcel: () => api.exportTableXlsx({
      title: `Lịch sử Phiên bản Mẫu ${f.code || 'MỚI'}`,
      sheetName: 'TemplateVersions',
      fileName: `template-${f.code || 'new'}.xlsx`,
      columns: [
        { header: 'Phiên bản', key: 'version', width: 12 },
        { header: 'Tiêu đề', key: 'subject', width: 28 },
        { header: 'Nội dung', key: 'body', width: 48 },
        { header: 'Ghi chú', key: 'changeNote', width: 24 },
        { header: 'Thời gian', key: 'createdAt', width: 20 }
      ],
      rows: versions.length > 0 ? versions : [{ version: f.version || 1, subject: f.subject, body: f.body, changeNote: 'Hiện tại', createdAt: '' }]
    }),
    onExportPdf: () => api.exportTablePdf({
      title: `HỒ SƠ MẪU THÔNG BÁO — ${f.code || 'TẠO MỚI'}`,
      subtitle: `${f.name || ''} · Kênh: ${CHANNELS[Number(f.channel)]} · Phân loại: ${f.category || 'Transactional'}`,
      fileName: `template-${f.code || 'new'}.pdf`,
      columns: [
        { header: 'Ver', key: 'version', width: 10 },
        { header: 'Tiêu đề', key: 'subject', width: 24 },
        { header: 'Nội dung', key: 'body', width: 44 }
      ],
      rows: versions.length > 0 ? versions : [{ version: f.version || 1, subject: f.subject, body: f.body }]
    })
  }, [f, versions])

  const handleSave = async () => {
    if (!f.name.trim()) {
      setMsg({ ok: false, text: 'Cần nhập Tên mẫu thông báo.' })
      return
    }
    setSaving(true)
    try {
      const r = await api.saveTemplate({
        ...f,
        channel: Number(f.channel),
        mediaUrls: await storeInlineMedia(mediaUrls),
        sampleDataJson: JSON.stringify(varValues)
      })
      setMsg({ ok: true, text: r.data?.msg || 'Đã lưu mẫu thông báo.' })
      if (isNew && r.data?.id) {
        nav(`/templates/${r.data.id}`, { replace: true })
      } else {
        await loadTemplate()
      }
    } catch (e) {
      setMsg({ ok: false, text: e.message })
    } finally {
      setSaving(false)
    }
  }

  const handlePublishVersion = async (v) => {
    try {
      const r = await api.publishTemplateVersion(f.id, v.id)
      setMsg({ ok: true, text: r.data?.msg || `Đã khôi phục phiên bản v${v.version || v.versionNumber}` })
      await loadTemplate()
    } catch (e) {
      setMsg({ ok: false, text: e.message })
    }
  }

  const handleDelete = async () => {
    if (!f.id || !confirm(`Xóa vĩnh viễn mẫu ${f.code}?`)) return
    try {
      await api.deleteTemplate(f.id)
      nav('/templates')
    } catch (e) {
      setMsg({ ok: false, text: e.message })
    }
  }

  const renderedSubject = previewRes?.renderedSubject ?? interpolateLocal(f.subject, varValues)
  const renderedBody = previewRes?.renderedBody ?? interpolateLocal(f.body, varValues)

  if (loading) return <SuitePendingStage scene="signal" className="notify-pending" label="Đang tải mẫu thông báo..." />

  return (
    <>
      <Flash msg={msg} />
      <div className="card">
        <div className="card-header" style={{ marginBottom: 10 }}>
          <div>
            <div className="muted" style={{ fontSize: 12, marginBottom: 4 }}>
              <Link to="/templates" style={{ color: 'var(--brand)', fontWeight: 600, textDecoration: 'none' }}>Soạn mẫu tin &amp; Bảng giá</Link>{' '}
              / <span className="mono">{isNew ? 'Tạo mới' : f.code}</span>
            </div>
            <div className="row" style={{ gap: 8, flexWrap: 'wrap' }}>
              <h1 className="card-title" style={{ margin: 0, fontSize: 19 }}>
                {isNew ? 'Soạn Mẫu Thông báo Đa kênh Mới' : `${f.name} (${f.code})`}
              </h1>
              <span className="badge primary">{CHANNELS[Number(f.channel)]}</span>
              {!isNew && <span className="pill mono">v{f.version || 1}</span>}
              {f.active ? <Badge text="Đang hoạt động" css="success" /> : <Badge text="Tạm tắt" css="secondary" />}
            </div>
          </div>
          <div className="row" style={{ gap: 8, flexWrap: 'wrap' }}>
            <button type="button" className="btn ghost sm" onClick={() => nav('/templates')}>← Danh sách Mẫu</button>
            {f.id > 0 && (
              <button type="button" className="btn ghost sm" onClick={() => nav(`/send?tpl=${encodeURIComponent(f.code)}`)}>
                <Icon name="send" size={14} /> Dùng mẫu để gửi
              </button>
            )}
            {f.id > 0 && (
              <button type="button" className="btn danger sm" onClick={handleDelete}>Xóa mẫu</button>
            )}
            <button type="button" className="btn sm" disabled={saving} onClick={handleSave}>
              {saving ? 'Đang lưu...' : 'Lưu mẫu thông báo'}
            </button>
          </div>
        </div>

        <div className="tabs" style={{ marginBottom: 14 }}>
          <button type="button" className={`tab-btn ${tab === 'editor' ? 'active' : ''}`} onClick={() => setTab('editor')}>
            1. Split Editor &amp; Live Preview ({CHANNELS[Number(f.channel)]})
          </button>
          {f.id > 0 && (
            <button type="button" className={`tab-btn ${tab === 'versions' ? 'active' : ''}`} onClick={() => setTab('versions')}>
              2. Lịch sử Phiên bản ({versions.length})
            </button>
          )}
        </div>

        {tab === 'editor' && (
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(360px, 1fr))', gap: 18, alignItems: 'start' }}>
            {/* LEFT: Metadata + Content Editor + Variable Tester */}
            <div style={{ display: 'grid', gap: 12 }}>
              <div className="form-grid">
                <Field label="Mã mẫu (Code)">
                  <input className="mono" value={f.code || ''} onChange={(e) => up('code', e.target.value)} placeholder="VD: ZNS_ORDER_PAID" />
                </Field>
                <Field label="Tên mẫu *">
                  <input value={f.name || ''} onChange={(e) => up('name', e.target.value)} placeholder="Xác nhận thanh toán đơn hàng" />
                </Field>
                <Field label="Kênh gửi chính">
                  <select value={f.channel} onChange={(e) => up('channel', Number(e.target.value))}>
                    {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
                  </select>
                </Field>
                <Field label="Phân loại tuân thủ">
                  <select value={f.category || 'Transactional'} onChange={(e) => up('category', e.target.value)}>
                    <option value="Transactional">Transactional (Giao dịch)</option>
                    <option value="OTP">OTP (Bảo mật P0)</option>
                    <option value="Marketing">Marketing (Tuân thủ NĐ 91)</option>
                  </select>
                </Field>
                <Field label="External Template ID (ZNS / Brandname)">
                  <input className="mono" value={f.externalTemplateId || ''} onChange={(e) => up('externalTemplateId', e.target.value)} placeholder="VD: ZNS-318902" />
                </Field>
                <div style={{ display: 'flex', alignItems: 'flex-end', paddingBottom: 6 }}>
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: 8, cursor: 'pointer', margin: 0 }}>
                    <input type="checkbox" checked={Boolean(f.active)} onChange={(e) => up('active', e.target.checked)} />
                    <span>Kích hoạt sử dụng mẫu này</span>
                  </label>
                </div>
              </div>

              <Field label="Tiêu đề (Subject / Push Title / ZNS Header)">
                <input value={f.subject || ''} onChange={(e) => up('subject', e.target.value)} placeholder="VD: Xác nhận đơn hàng {{order_code}}" />
              </Field>

              <Field label="Nội dung mẫu tin (hỗ trợ biến {{ten_bien}})">
                <textarea rows={7} className="mono" style={{ fontSize: 13, lineHeight: 1.5 }} value={f.body || ''} onChange={(e) => up('body', e.target.value)} />
              </Field>

              <div>
                <label>Ảnh / Video MP4 / Tài liệu PDF đính kèm (ZNS / Email)</label>
                <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
                  <input
                    style={{ flex: 1, minWidth: 200 }}
                    value={mediaUrls}
                    onChange={(e) => setMediaUrls(e.target.value)}
                    placeholder="Dán URL Ảnh, Video MP4/WebM hoặc PDF (ngăn cách ; hoặc xuống dòng)..."
                  />
                  <label className="btn ghost sm" style={{ margin: 0, cursor: 'pointer' }}>
                    {uploading ? 'Đang tải lên…' : '+ Chọn Ảnh / Video / PDF'}
                    <input
                      type="file"
                      disabled={uploading}
                      accept="image/*,video/mp4,video/webm,.pdf,application/pdf"
                      style={{ display: 'none' }}
                      onChange={(ev) => {
                        const file = ev.target.files?.[0]; ev.target.value = ''; if (!file) return
                        setUploading(true)
                        uploadMedia(file)
                          .then((url) => { setMediaUrls((m) => (m ? `${m}\n${url}` : url)); setMsg({ ok: true, text: `Đã tải ${file.name} lên. Bấm Lưu mẫu thông báo để giữ lại.` }) })
                          .catch((e) => setMsg({ ok: false, text: e.message }))
                          .finally(() => setUploading(false))
                      }}
                    />
                  </label>
                </div>
              </div>

              <div>
                <div className="row" style={{ justifyContent: 'space-between', marginBottom: 6 }}>
                  <strong style={{ fontSize: 13 }}>Biến động phát hiện ({vars.length}) — Nhập dữ liệu thử nghiệm</strong>
                  <button type="button" className="btn ghost xs" onClick={runPreview}><Icon name="refresh" size={12} /> Tính lại cước &amp; segment</button>
                </div>
                {vars.length > 0 ? (
                  <div className="form-grid">
                    {vars.map((v) => (
                      <Field key={v} label={`{{${v}}}`}>
                        <input
                          value={varValues[v] ?? ''}
                          onChange={(e) => setVarValues((prev) => ({ ...prev, [v]: e.target.value }))}
                          placeholder={`Giá trị cho ${v}...`}
                        />
                      </Field>
                    ))}
                  </div>
                ) : (
                  <div className="muted">Chưa có biến {'{{var}}'} trong nội dung mẫu.</div>
                )}
              </div>
            </div>

            {/* RIGHT: Live Channel Preview + Segment & Cost Estimator */}
            <div style={{ display: 'grid', gap: 14 }}>
              <div style={{ padding: 14, borderRadius: 10, background: 'var(--surface-subtle, #f8fafc)', border: '1px solid #e2e8f0' }}>
                <div className="row" style={{ justifyContent: 'space-between', marginBottom: 10 }}>
                  <strong style={{ fontSize: 13.5 }}>Live Preview — {CHANNELS[Number(f.channel)]}</strong>
                  <div className="row" style={{ gap: 4 }}>
                    {CHANNELS.slice(0, 4).map((c, idx) => (
                      <button
                        key={c}
                        type="button"
                        className={`btn xs ${Number(f.channel) === idx ? '' : 'ghost'}`}
                        onClick={() => up('channel', idx)}
                      >
                        {c}
                      </button>
                    ))}
                  </div>
                </div>

                <ChannelMockupPreview
                  channelIdx={f.channel}
                  code={f.code}
                  subject={renderedSubject}
                  body={renderedBody}
                  externalTemplateId={f.externalTemplateId}
                  mediaUrls={mediaUrls}
                />
              </div>

              {previewRes && (
                <div className="sms-counter" style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'center' }}>
                  <span className="badge primary">{previewRes.encoding || 'UTF-8'}</span>
                  <span className="tnum"><strong>{previewRes.charCount ?? renderedBody.length}</strong> ký tự</span>
                  <span className="tnum"><strong>{previewRes.segments ?? 1}</strong> segment ({previewRes.singleSegmentLimit ?? 160}/{previewRes.concatSegmentLimit ?? 153})</span>
                  <span className="tnum" style={{ marginLeft: 'auto', fontWeight: 800, color: 'var(--brand)' }}>
                    Cước dự kiến: {fmtVnd(previewRes.estimatedCostVnd)}
                  </span>
                </div>
              )}
            </div>
          </div>
        )}

        {tab === 'versions' && (
          <div className="table-wrap" data-no-row-detail="true">
            <table>
              <thead>
                <tr>
                  <th>Phiên bản</th>
                  <th>Tiêu đề</th>
                  <th>Nội dung snapshot</th>
                  <th>Ghi chú thay đổi</th>
                  <th>Thời gian</th>
                  <th className="right">Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {versions.map((v) => {
                  const verNum = v.version ?? v.versionNumber
                  const isCurrent = verNum === f.version || v.isPublished
                  return (
                    <tr key={v.id}>
                      <td className="mono"><strong>v{verNum}</strong></td>
                      <td>{v.subject || '—'}</td>
                      <td style={{ whiteSpace: 'pre-wrap', fontSize: 12.5 }}>{v.body}</td>
                      <td className="muted">{v.changeNote || 'Snapshot'}</td>
                      <td className="muted tnum" style={{ fontSize: 12 }}>{fmtDateTime(v.createdAt)}</td>
                      <td className="right">
                        {isCurrent ? (
                          <Badge text="Đang dùng" css="success" />
                        ) : (
                          <button type="button" className="btn ghost xs" onClick={() => handlePublishVersion(v)}>Khôi phục &amp; Publish</button>
                        )}
                      </td>
                    </tr>
                  )
                })}
                {versions.length === 0 && (
                  <tr><td colSpan={6} className="muted" style={{ padding: 18, textAlign: 'center' }}>Chưa có lịch sử phiên bản cũ.</td></tr>
                )}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </>
  )
}

// ============================================================================
// 2. CAMPAIGN DETAIL PAGE (/campaigns/:id) — Funnel + Cost + Notifications
// ============================================================================
export function CampaignDetailPage() {
  const { id } = useParams()
  const nav = useNavigate()

  const [campaign, setCampaign] = useState(null)
  const [segment, setSegment] = useState(null)
  const [notifications, setNotifications] = useState([])
  const [loading, setLoading] = useState(true)
  const [schedOpen, setSchedOpen] = useState(false)
  const [schedTime, setSchedTime] = useState('')
  const [schedQuiet, setSchedQuiet] = useState(true)
  const [msg, setMsg] = useState(null)

  const loadAll = useCallback(async () => {
    setLoading(true)
    try {
      const [rc, rs, rn] = await Promise.all([
        api.campaigns(),
        api.audiences(),
        api.notifications()
      ])
      const camps = rc.data?.items || rc.data || []
      const found = camps.find((c) => String(c.id) === String(id) || String(c.code).toLowerCase() === String(id).toLowerCase()) || null
      setCampaign(found)
      const segs = rs.data?.items || rs.data || []
      setSegment(found?.segmentId ? segs.find((s) => s.id === found.segmentId) || null : null)
      const notifs = rn.data?.items || rn.data || []
      if (found) {
        const matched = notifs.filter(
          (n) =>
            n.campaignId === found.id
        )
        setNotifications(matched)
      }
    } catch (e) {
      setMsg({ ok: false, text: e.message })
    } finally {
      setLoading(false)
    }
  }, [id])

  useEffect(() => { loadAll() }, [loadAll])

  const runAction = async (fn) => {
    try {
      const r = await fn()
      setMsg({ ok: true, text: r.data?.msg || 'Đã thực thi thành công.' })
      await loadAll()
    } catch (e) {
      setMsg({ ok: false, text: e.message })
    }
  }

  useVinaPageExport({
    title: campaign ? `Chiến dịch ${campaign.code} — ${campaign.name}` : 'Chi tiết Chiến dịch',
    onExportExcel: () => api.exportTableXlsx({
      title: `Nhật ký giao tin Chiến dịch ${campaign?.code || id}`,
      sheetName: 'CampaignNotifs',
      fileName: `campaign-${campaign?.code || id}.xlsx`,
      columns: [
        { header: 'Người nhận', key: 'recipient', width: 22 },
        { header: 'Kênh', key: 'channelText', width: 12 },
        { header: 'Mẫu', key: 'templateCode', width: 20 },
        { header: 'Trạng thái', key: 'statusText', width: 14 },
        { header: 'Thời gian', key: 'createdAt', width: 20 }
      ],
      rows: notifications.map((n) => ({
        recipient: n.toAddress || '—',
        channelText: n.channelText || CHANNELS[n.channel] || '—',
        templateCode: n.template || '—',
        statusText: n.statusText || NSTATUS[n.status] || String(n.status),
        createdAt: fmtDateTime(n.createdAt)
      }))
    }),
    onExportPdf: () => api.exportTablePdf({
      title: `BÁO CÁO CHIẾN DỊCH — ${campaign?.code || id}`,
      subtitle: `${campaign?.name || ''} · Đã gửi: ${campaign?.sentCount ?? 0}/${campaign?.totalTargetCount ?? 0} · Cước thực: ${fmtVnd(campaign?.actualCostVnd)}`,
      fileName: `campaign-${campaign?.code || id}.pdf`,
      columns: [
        { header: 'Người nhận', key: 'recipient', width: 22 },
        { header: 'Kênh', key: 'channelText', width: 12 },
        { header: 'Trạng thái', key: 'statusText', width: 14 },
        { header: 'Thời gian', key: 'createdAt', width: 20 }
      ],
      rows: notifications.map((n) => ({
        recipient: n.toAddress || '—',
        channelText: n.channelText || CHANNELS[n.channel] || '—',
        statusText: n.statusText || NSTATUS[n.status] || String(n.status),
        createdAt: fmtDateTime(n.createdAt)
      }))
    })
  }, [campaign, notifications, id])

  if (loading && !campaign) return <SuitePendingStage scene="signal" className="notify-pending" label={`Đang tải chi tiết chiến dịch #${id}...`} />
  if (!campaign) {
    return (
      <div className="card">
        <h2 className="card-title">Không tìm thấy chiến dịch #{id}</h2>
        <button type="button" className="btn sm" onClick={() => nav('/campaigns')}>← Quay lại Danh sách Chiến dịch</button>
      </div>
    )
  }

  const target = Math.max(1, Number(campaign.totalTargetCount || 0))
  const sent = Number(campaign.sentCount || 0)
  const delivered = Number(campaign.deliveredCount || 0)
  const failed = Number(campaign.failedCount || 0)
  const sentPct = Math.min(100, Math.round((sent / target) * 100))
  const deliveredPct = Math.min(100, Math.round((delivered / target) * 100))
  const failedPct = Math.min(100, Math.round((failed / target) * 100))
  const statusCss = (st) => st === 'Completed' ? 'success' : st === 'Scheduled' ? 'info' : st === 'Running' ? 'primary' : st === 'Paused' ? 'warning' : st === 'Cancelled' ? 'danger' : 'secondary'

  return (
    <>
      <Flash msg={msg} />
      <div className="card">
        <div className="card-header" style={{ marginBottom: 12 }}>
          <div>
            <div className="muted" style={{ fontSize: 12, marginBottom: 4 }}>
              <Link to="/campaigns" style={{ color: 'var(--brand)', fontWeight: 600, textDecoration: 'none' }}>Chiến dịch &amp; Nhóm khách nhận</Link>{' '}
              / <span className="mono">{campaign.code}</span>
            </div>
            <div className="row" style={{ gap: 8, flexWrap: 'wrap' }}>
              <h1 className="card-title" style={{ margin: 0, fontSize: 19 }}>{campaign.name}</h1>
              <span className="badge primary">{campaign.channelText}</span>
              <Badge text={CAMPAIGN_STATUS[campaign.status] || campaign.status} css={statusCss(campaign.status)} />
              {campaign.respectQuietHours && <span className="pill">NĐ 91 · Tránh 22h–07h</span>}
            </div>
          </div>
          <div className="row" style={{ gap: 6, flexWrap: 'wrap' }}>
            <button type="button" className="btn ghost sm" onClick={() => nav('/campaigns')}>← Danh sách Chiến dịch</button>
            {canRunCampaign(campaign) && <button
              type="button"
              className="btn ghost sm"
              onClick={() => {
                setSchedTime(localInput(new Date(Date.now() + 3600000)))
                setSchedQuiet(Boolean(campaign.respectQuietHours))
                setSchedOpen(true)
              }}
            >
              Hẹn giờ
            </button>}
            {canRunCampaign(campaign) && <button type="button" className="btn success sm" onClick={() => { if (confirm(`Gửi tin ngay cho ${campaign.totalTargetCount} người của chiến dịch ${campaign.code}?`)) runAction(() => api.executeCampaign(campaign.id)) }}>Chạy ngay</button>}
            {['Scheduled', 'Running'].includes(campaign.status) && (
              <button type="button" className="btn ghost sm" onClick={() => runAction(() => api.pauseCampaign(campaign.id))}>Tạm dừng</button>
            )}
            {campaign.status !== 'Cancelled' && campaign.status !== 'Completed' && (
              <button type="button" className="btn danger sm" onClick={() => { if (confirm(`Hủy chiến dịch ${campaign.code}? Hủy rồi không chạy lại được.`)) runAction(() => api.cancelCampaign(campaign.id)) }}>Hủy chiến dịch</button>
            )}
          </div>
        </div>

        {/* Funnel + Cost Grid */}
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(320px, 1fr))', gap: 16 }}>
          <div style={{ padding: 14, borderRadius: 10, border: '1px solid #e2e8f0', background: '#f8fafc' }}>
            <h3 style={{ margin: '0 0 12px', fontSize: 14.5 }}>Phễu Chuyển đổi Giao tin (Delivery Funnel)</h3>
            {[
              { label: '1. Tổng Mục tiêu (Target)', val: campaign.totalTargetCount || 0, pct: 100, color: '#334155' },
              { label: '2. Đã phát đi (Sent)', val: sent, pct: sentPct, color: '#1d4ed8' },
              { label: '3. Giao thành công (Delivered)', val: delivered, pct: deliveredPct, color: '#00703c' },
              { label: '4. Lỗi / Đẩy DLQ (Failed)', val: failed, pct: failedPct, color: '#dc2626' }
            ].map((row) => (
              <div key={row.label} style={{ marginBottom: 10 }}>
                <div className="row" style={{ justifyContent: 'space-between', fontSize: 12.5, marginBottom: 4 }}>
                  <span>{row.label}</span>
                  <strong className="tnum">{row.val.toLocaleString('vi-VN')} ({row.pct}%)</strong>
                </div>
                <div style={{ height: 8, background: '#e2e8f0', borderRadius: 99, overflow: 'hidden' }}>
                  <div style={{ width: `${row.pct}%`, height: '100%', background: row.color }} />
                </div>
              </div>
            ))}
          </div>

          <div style={{ padding: 14, borderRadius: 10, border: '1px solid #e2e8f0', background: '#fff' }}>
            <h3 style={{ margin: '0 0 12px', fontSize: 14.5 }}>Chi phí Viễn thông &amp; Cấu hình</h3>
            <div className="dl" style={{ marginBottom: 0 }}>
              <div className="dl-item"><span className="k">Cước dự kiến</span><span className="v tnum"><strong>{fmtVnd(campaign.estimatedCostVnd)}</strong></span></div>
              <div className="dl-item"><span className="k">{notifications.some((n) => n.resultCode === 'SIM') ? 'Cước tạm tính, kênh chưa nối' : 'Cước thực tế phát sinh'}</span><span className="v tnum"><strong style={{ color: 'var(--brand)' }}>{fmtVnd(campaign.actualCostVnd)}</strong></span></div>
              <div className="dl-item"><span className="k">Mẫu tin áp dụng</span><span className="v mono">{campaign.templateCode || 'Custom'}</span></div>
              <div className="dl-item">
                <span className="k">Phân khúc Audience</span>
                <span className="v">
                  {segment ? (
                    <Link to={`/audiences/${segment.id}`} style={{ color: 'var(--brand)', fontWeight: 700, textDecoration: 'none' }}>
                      {segment.code} — {segment.name} ({segment.estimatedContacts}) →
                    </Link>
                  ) : 'Chưa chọn nhóm khách nhận'}
                </span>
              </div>
              <div className="dl-item"><span className="k">Lịch chạy</span><span className="v">{campaign.scheduledAt ? fmtDateTime(campaign.scheduledAt) : 'Chưa hẹn'}</span></div>
              <div className="dl-item"><span className="k">Bắt đầu / Hoàn tất</span><span className="v">{fmtDateTime(campaign.startedAt)} / {fmtDateTime(campaign.completedAt)}</span></div>
            </div>
          </div>
        </div>
      </div>

      {/* Notifications Log Table */}
      <div className="card">
        <div className="card-header">
          <h2 className="card-title">Tin đã gửi trong chiến dịch ({notifications.length})</h2>
        </div>
        <div className="table-wrap" data-no-row-detail="true">
          <table>
            <thead>
              <tr>
                <th>Người nhận</th>
                <th>Kênh</th>
                <th>Mẫu</th>
                <th>Nội dung rút gọn</th>
                <th>Trạng thái</th>
                <th>Thời điểm</th>
              </tr>
            </thead>
            <tbody>
              {notifications.map((n) => (
                <tr key={n.id}>
                  <td className="mono" style={{ fontWeight: 600 }}>{n.toAddress || '—'}</td>
                  <td><span className="badge primary">{n.channelText || CHANNELS[n.channel] || '—'}</span></td>
                  <td className="mono">{n.template || '—'}</td>
                  <td className="muted"><span className="cell-ellipsis" title={n.body}>{n.subject || n.body}</span></td>
                  <td>
                    <Badge
                      text={n.statusText || NSTATUS[n.status] || String(n.status)}
                      css={n.status === 2 ? 'success' : n.status === 3 ? 'danger' : n.status === 1 ? (n.resultCode === 'SIM' ? 'warning' : 'info') : 'secondary'}
                    />
                  </td>
                  <td className="muted tnum" style={{ fontSize: 12 }}>{fmtDateTime(n.createdAt)}</td>
                </tr>
              ))}
              {notifications.length === 0 && (
                <tr><td colSpan={6} className="muted" style={{ padding: 18, textAlign: 'center' }}>Chưa có bản ghi gửi tin nào liên kết với chiến dịch này.</td></tr>
              )}
            </tbody>
          </table>
        </div>
      </div>

      {schedOpen && (
        <Modal
          title={`Hẹn giờ Chiến dịch ${campaign.code}`}
          onClose={() => setSchedOpen(false)}
          footer={
            <button
              type="button"
              className="btn sm"
              onClick={() => runAction(() => api.scheduleCampaign(campaign.id, { scheduledAt: schedTime || null, respectQuietHours: schedQuiet })).then(() => setSchedOpen(false))}
            >
              Xác nhận Lên lịch
            </button>
          }
        >
          <Field label="Thời điểm phát tin dự kiến">
            <input type="datetime-local" value={schedTime} onChange={(e) => setSchedTime(e.target.value)} />
          </Field>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 12 }}>
            <input type="checkbox" checked={schedQuiet} onChange={(e) => setSchedQuiet(e.target.checked)} />
            <span>Tự động dời sang 07:05 sáng nếu rơi vào giờ im lặng (22:00 - 07:00)</span>
          </label>
        </Modal>
      )}
    </>
  )
}

// ============================================================================
// 3. AUDIENCE DETAIL PAGE (/audiences/:id)
// ============================================================================
export function AudienceDetailPage() {
  const { id } = useParams()
  const nav = useNavigate()

  const [segment, setSegment] = useState(null)
  const [contacts, setContacts] = useState([])
  const [contactQ, setContactQ] = useState('')
  const [loading, setLoading] = useState(true)
  const [newContact, setNewContact] = useState({
    fullName: '',
    phone: '',
    email: '',
    tags: 'vip',
    optInZalo: true,
    optInSms: true,
    optInEmail: true,
    isSuppressed: false
  })
  const [msg, setMsg] = useState(null)

  const loadAll = useCallback(async () => {
    setLoading(true)
    try {
      const [rs, rc] = await Promise.all([
        api.audiences(),
        api.audienceContacts(Number(id), contactQ.trim() || null)
      ])
      const segs = rs.data?.items || rs.data || []
      setSegment(segs.find((s) => String(s.id) === String(id)) || null)
      setContacts(rc.data || [])
    } catch (e) {
      setMsg({ ok: false, text: e.message })
    } finally {
      setLoading(false)
    }
  }, [id, contactQ])

  useEffect(() => { loadAll() }, [loadAll])

  useVinaPageExport({
    title: segment ? `Danh bạ Phân khúc ${segment.code}` : `Phân khúc Audience #${id}`,
    onExportExcel: () => api.exportTableXlsx({
      title: `Danh bạ Phân khúc ${segment?.name || id}`,
      sheetName: 'AudienceContacts',
      fileName: `audience-${segment?.code || id}.xlsx`,
      columns: [
        { header: 'Họ tên', key: 'fullName', width: 26 },
        { header: 'SĐT', key: 'phone', width: 16 },
        { header: 'Email', key: 'email', width: 26 },
        { header: 'Opt-In ZNS', key: 'optInZalo', width: 12 },
        { header: 'Opt-In SMS', key: 'optInSms', width: 12 },
        { header: 'DNC Chặn', key: 'isSuppressed', width: 12 }
      ],
      rows: contacts
    }),
    onExportPdf: () => api.exportTablePdf({
      title: `DANH BẠ PHÂN KHÚC — ${segment?.code || id}`,
      subtitle: `${segment?.name || ''} · Tổng ${contacts.length} liên hệ`,
      fileName: `audience-${segment?.code || id}.pdf`,
      columns: [
        { header: 'Họ tên', key: 'fullName', width: 24 },
        { header: 'SĐT', key: 'phone', width: 16 },
        { header: 'Email', key: 'email', width: 24 },
        { header: 'DNC', key: 'isSuppressed', width: 10 }
      ],
      rows: contacts
    })
  }, [segment, contacts, id])

  const handleAddContact = async (e) => {
    e.preventDefault()
    if (!newContact.fullName.trim()) {
      setMsg({ ok: false, text: 'Cần nhập Họ tên liên hệ.' })
      return
    }
    try {
      await api.addAudienceContact(Number(id), newContact)
      setNewContact({ fullName: '', phone: '', email: '', tags: 'vip', optInZalo: true, optInSms: true, optInEmail: true, isSuppressed: false })
      setMsg({ ok: true, text: 'Đã thêm liên hệ vào phân khúc.' })
      await loadAll()
    } catch (ex) {
      setMsg({ ok: false, text: ex.message })
    }
  }

  const handleDeleteContact = async (cid) => {
    if (!confirm('Xóa liên hệ này khỏi nhóm?')) return
    try {
      await api.deleteAudienceContact(cid)
      setMsg({ ok: true, text: 'Đã xóa liên hệ khỏi phân khúc.' })
      await loadAll()
    } catch (ex) {
      setMsg({ ok: false, text: ex.message })
    }
  }

  if (loading && !segment) return <SuitePendingStage scene="signal" className="notify-pending" label={`Đang tải phân khúc Audience #${id}...`} />
  if (!segment) {
    return (
      <div className="card">
        <h2 className="card-title">Không tìm thấy phân khúc Audience #{id}</h2>
        <button type="button" className="btn sm" onClick={() => nav('/campaigns')}>← Quay lại Chiến dịch &amp; Audience</button>
      </div>
    )
  }

  const zaloCount = contacts.filter((c) => c.optInZalo && !c.isSuppressed).length
  const smsCount = contacts.filter((c) => c.optInSms && !c.isSuppressed).length
  const dncCount = contacts.filter((c) => c.isSuppressed).length

  return (
    <>
      <Flash msg={msg} />
      <div className="card">
        <div className="card-header" style={{ marginBottom: 12 }}>
          <div>
            <div className="muted" style={{ fontSize: 12, marginBottom: 4 }}>
              <Link to="/campaigns" style={{ color: 'var(--brand)', fontWeight: 600, textDecoration: 'none' }}>Phân khúc Audience</Link>{' '}
              / <span className="mono">{segment.code}</span>
            </div>
            <div className="row" style={{ gap: 8, flexWrap: 'wrap' }}>
              <h1 className="card-title" style={{ margin: 0, fontSize: 19 }}>{segment.name}</h1>
              <span className="badge primary mono">{segment.code}</span>
            </div>
            <div className="muted" style={{ marginTop: 4 }}>{segment.description} · Rule: <span className="mono">{segment.filterRuleJson}</span></div>
          </div>
          <button type="button" className="btn ghost sm" onClick={() => nav('/campaigns')}>← Quay lại Danh sách</button>
        </div>

        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: 12, marginBottom: 16 }}>
          <div className="kpi"><div className="kpi-label">Tổng liên hệ</div><div className="kpi-val">{contacts.length}</div></div>
          <div className="kpi"><div className="kpi-label">Opt-In Zalo ZNS</div><div className="kpi-val" style={{ color: 'var(--brand)' }}>{zaloCount}</div></div>
          <div className="kpi"><div className="kpi-label">Opt-In SMS</div><div className="kpi-val">{smsCount}</div></div>
          <div className="kpi"><div className="kpi-label">Danh sách chặn DNC</div><div className="kpi-val" style={{ color: dncCount > 0 ? '#dc2626' : 'var(--ok)' }}>{dncCount}</div></div>
        </div>

        {/* Add Contact Inline Form */}
        <form onSubmit={handleAddContact} className="card" style={{ background: 'var(--surface-subtle, #f8fafc)', marginBottom: 16 }}>
          <div className="section-h" style={{ marginTop: 0 }}>Thêm liên hệ mới vào phân khúc {segment.code}</div>
          <div className="form-grid">
            <Field label="Họ tên *"><input required value={newContact.fullName} onChange={(e) => setNewContact({ ...newContact, fullName: e.target.value })} /></Field>
            <Field label="SĐT (Zalo / SMS)"><input className="mono" value={newContact.phone} onChange={(e) => setNewContact({ ...newContact, phone: e.target.value })} /></Field>
            <Field label="Email"><input className="mono" value={newContact.email} onChange={(e) => setNewContact({ ...newContact, email: e.target.value })} /></Field>
            <Field label="Nhãn (Tags)"><input value={newContact.tags} onChange={(e) => setNewContact({ ...newContact, tags: e.target.value })} /></Field>
          </div>
          <div className="row" style={{ marginTop: 10, justifyContent: 'space-between', flexWrap: 'wrap', gap: 12 }}>
            <div className="row" style={{ gap: 14, flexWrap: 'wrap' }}>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, margin: 0 }}>
                <input type="checkbox" checked={newContact.optInZalo} onChange={(e) => setNewContact({ ...newContact, optInZalo: e.target.checked })} /> Opt-In ZNS
              </label>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, margin: 0 }}>
                <input type="checkbox" checked={newContact.optInSms} onChange={(e) => setNewContact({ ...newContact, optInSms: e.target.checked })} /> Opt-In SMS
              </label>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, margin: 0 }}>
                <input type="checkbox" checked={newContact.optInEmail} onChange={(e) => setNewContact({ ...newContact, optInEmail: e.target.checked })} /> Opt-In Email
              </label>
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, margin: 0, color: '#dc2626' }}>
                <input type="checkbox" checked={newContact.isSuppressed} onChange={(e) => setNewContact({ ...newContact, isSuppressed: e.target.checked })} /> Đưa vào DNC
              </label>
            </div>
            <button type="submit" className="btn sm"><Icon name="plus" size={14} /> Thêm liên hệ</button>
          </div>
        </form>

        <div className="filter-bar">
          <div className="f-item">
            <label>Lọc liên hệ trong danh bạ</label>
            <input placeholder="Tìm theo họ tên, SĐT, email..." value={contactQ} onChange={(e) => setContactQ(e.target.value)} />
          </div>
        </div>

        <div className="table-wrap" data-no-row-detail="true">
          <table>
            <thead>
              <tr>
                <th>Họ tên</th>
                <th>SĐT</th>
                <th>Email</th>
                <th>Nhãn</th>
                <th>Trạng thái Opt-In / DNC</th>
                <th className="right">Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {contacts.map((ct) => (
                <tr key={ct.id}>
                  <td><strong>{ct.fullName}</strong></td>
                  <td className="mono">{ct.phone || '—'}</td>
                  <td className="mono">{ct.email || '—'}</td>
                  <td><span className="pill">{ct.tags || '—'}</span></td>
                  <td>
                    {ct.isSuppressed ? (
                      <Badge text="DNC Chặn gửi" css="danger" />
                    ) : (
                      <div className="row" style={{ gap: 4 }}>
                        {ct.optInZalo && <span className="badge primary">ZNS</span>}
                        {ct.optInSms && <span className="pill">SMS</span>}
                        {ct.optInEmail && <span className="pill">Email</span>}
                      </div>
                    )}
                  </td>
                  <td className="right">
                    <button type="button" className="btn gray xs" title="Xóa" onClick={() => handleDeleteContact(ct.id)}>
                      <Icon name="trash" size={12} />
                    </button>
                  </td>
                </tr>
              ))}
              {contacts.length === 0 && (
                <tr><td colSpan={6} className="muted" style={{ padding: 18, textAlign: 'center' }}>Chưa có liên hệ nào trong phân khúc này.</td></tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </>
  )
}
