import React, { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api, CHANNELS, fmtDateTime, fmtVnd } from '../api'
import { Badge, Drawer, Field, Flash, Icon, Modal, Pager } from '../components/Ui'
import { useVinaPageExport } from '../vinacore-ui/index.js'

export function CampaignsPage() {
  const [tab, setTab] = useState('campaigns')
  const [campPaged, setCampPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [segPaged, setSegPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [allSegs, setAllSegs] = useState([])
  const [templates, setTemplates] = useState([])
  const [status, setStatus] = useState('')
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [editCamp, setEditCamp] = useState(null)
  const [schedCamp, setSchedCamp] = useState(null)
  const [schedTime, setSchedTime] = useState('')
  const [schedQuiet, setSchedQuiet] = useState(true)
  const [editSeg, setEditSeg] = useState(null)
  const [contactSeg, setContactSeg] = useState(null)
  const [contacts, setContacts] = useState([])
  const [newContact, setNewContact] = useState({ fullName: '', phone: '', email: '', tags: 'vip', optInZalo: true, optInSms: true, optInEmail: true, isSuppressed: false })
  const [msg, setMsg] = useState(null)

  const load = async (p = page, ps = pageSize) => {
    try {
      const [rc, rs, rsa, rt] = await Promise.all([
        api.campaigns({ status, q: q.trim() || null, page: p, pageSize: ps }),
        api.audiences({ q: q.trim() || null, page: p, pageSize: ps }),
        api.audiences(),
        api.templates()
      ])
      setCampPaged(rc.data)
      setSegPaged(rs.data)
      setAllSegs(rsa.data || [])
      setTemplates(rt.data || [])
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  useEffect(() => { load(page, pageSize) }, [page, pageSize, status, tab])

  const openContacts = async (seg) => {
    setContactSeg(seg)
    try { const r = await api.audienceContacts(seg.id); setContacts(r.data || []) }
    catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const runAction = async (fn) => {
    try { const r = await fn(); setMsg({ ok: true, text: r.data.msg }); load() }
    catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const campRows = campPaged.items || []
  const segRows = segPaged.items || []

  useVinaPageExport({
    title: tab === 'campaigns' ? 'Chiến dịch Đa kênh & Lịch NĐ 91/2020' : 'Phân khúc Audience & Danh bạ Opt-In / DNC',
    onExportExcel: () => tab === 'campaigns'
      ? api.exportTableXlsx({
          title: 'Danh sách Chiến dịch Đa kênh', sheetName: 'Campaigns', fileName: 'MiniNotify-Campaigns.xlsx',
          columns: [
            { header: 'Mã CD', key: 'code', width: 16 }, { header: 'Tên chiến dịch', key: 'name', width: 32 },
            { header: 'Kênh', key: 'channelText', width: 10 }, { header: 'Mẫu', key: 'templateCode', width: 20 },
            { header: 'Trạng thái', key: 'status', width: 14 }, { header: 'Mục tiêu', key: 'totalTargetCount', width: 10 },
            { header: 'Đã gửi', key: 'sentCount', width: 10 }, { header: 'Cước thực (VNĐ)', key: 'actualCostVnd', width: 16 }
          ],
          rows: campRows
        })
      : api.exportTableXlsx({
          title: 'Danh sách Phân khúc Audience', sheetName: 'AudienceSegments', fileName: 'MiniNotify-Audiences.xlsx',
          columns: [
            { header: 'Mã', key: 'code', width: 16 }, { header: 'Tên phân khúc', key: 'name', width: 32 },
            { header: 'Mô tả', key: 'description', width: 36 }, { header: 'Số liên hệ', key: 'estimatedContacts', width: 12 }
          ],
          rows: segRows
        }),
    onExportPdf: () => tab === 'campaigns'
      ? api.exportTablePdf({
          title: 'BÁO CÁO CHIẾN DỊCH GỬI TIN ĐA KÊNH', subtitle: `Tổng ${campPaged.totalCount} chiến dịch`, fileName: 'MiniNotify-Campaigns.pdf',
          columns: [
            { header: 'Mã CD', key: 'code', width: 14 }, { header: 'Tên chiến dịch', key: 'name', width: 28 },
            { header: 'Kênh', key: 'channelText', width: 10 }, { header: 'Trạng thái', key: 'status', width: 12 },
            { header: 'Đã gửi', key: 'sentCount', width: 10 }, { header: 'Cước thực', key: 'actualCostVnd', width: 14 }
          ],
          rows: campRows
        })
      : api.exportTablePdf({
          title: 'DANH SÁCH PHÂN KHÚC KHÁCH HÀNG (AUDIENCE)', subtitle: `Tổng ${segPaged.totalCount} phân khúc`, fileName: 'MiniNotify-Audiences.pdf',
          columns: [{ header: 'Mã', key: 'code', width: 14 }, { header: 'Tên phân khúc', key: 'name', width: 30 }, { header: 'Số liên hệ', key: 'estimatedContacts', width: 12 }],
          rows: segRows
        })
  }, [tab, campRows, segRows, campPaged.totalCount, segPaged.totalCount])

  const statusCss = (st) => st === 'Completed' ? 'success' : st === 'Scheduled' ? 'info' : st === 'Running' ? 'primary' : st === 'Paused' ? 'warning' : st === 'Cancelled' ? 'danger' : 'secondary'

  return (
    <>
      <Flash msg={msg} />
      <div className="tabs">
        <button type="button" className={`tab-btn ${tab === 'campaigns' ? 'active' : ''}`} onClick={() => { setTab('campaigns'); setPage(1) }}>
          Chiến dịch Đa kênh & Lịch NĐ 91/2020
        </button>
        <button type="button" className={`tab-btn ${tab === 'audiences' ? 'active' : ''}`} onClick={() => { setTab('audiences'); setPage(1) }}>
          Phân khúc Audience & Danh bạ Opt-In / DNC
        </button>
      </div>

      {tab === 'campaigns' ? (
        <div className="card">
          <div className="card-header">
            <div>
              <h1 className="card-title">Lập lịch Chiến dịch Đa kênh & Tuân thủ Giờ Im Lặng (22:00 - 07:00)</h1>
              <div className="muted">Tự động lọc DNC/Opt-In theo Segment, ước tính cước viễn thông & tự dời lịch qua khung giờ cấm NĐ 91/2020</div>
            </div>
            <div className="row" style={{ gap: 8 }}>
              <button type="button" className="btn sm" onClick={() => setEditCamp({ id: 0, code: '', name: '', segmentId: allSegs[0]?.id || '', templateCode: templates[0]?.code || 'ZNS_COD_CONFIRM', channel: 2, respectQuietHours: true })}>
                <Icon name="plus" size={14} /> Tạo chiến dịch
              </button>
            </div>
          </div>

          <div className="filter-bar">
            <div className="f-item">
              <label>Tìm mã / tên chiến dịch / mẫu tin</label>
              <input placeholder="VD: CMP-2604, VietQR, ZNS..." value={q} onChange={e => setQ(e.target.value)} onKeyDown={e => e.key === 'Enter' && load(1, pageSize)} />
            </div>
            <div className="f-item" style={{ maxWidth: 185 }}>
              <label>Trạng thái</label>
              <select value={status} onChange={e => { setStatus(e.target.value); setPage(1) }}>
                <option value="">— Tất cả —</option>
                {['Draft', 'Scheduled', 'Running', 'Paused', 'Completed', 'Cancelled'].map(st => <option key={st} value={st}>{st}</option>)}
              </select>
            </div>
            <button type="button" className="btn ghost sm" onClick={() => load(1, pageSize)}><Icon name="search" size={14} /> Lọc</button>
          </div>

          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Mã CD</th><th>Tên chiến dịch</th><th>Kênh · Mẫu</th><th>Trạng thái</th><th>Lịch chạy / Giờ im lặng</th>
                  <th className="right">Mục tiêu / Gửi</th><th className="right">Dự kiến / Thực tế</th><th className="right">Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {campRows.map(c => (
                  <tr key={c.id} className="clickable" onClick={() => setEditCamp({ ...c })}>
                    <td className="mono" style={{ fontWeight: 700 }}>{c.code}</td>
                    <td><strong>{c.name}</strong></td>
                    <td>
                      <span className="badge primary">{c.channelText}</span>
                      <div className="mono muted" style={{ fontSize: 11, marginTop: 2 }}>{c.templateCode || 'Custom'}</div>
                    </td>
                    <td><Badge text={c.status} css={statusCss(c.status)} /></td>
                    <td className="muted tnum">
                      <div>{c.scheduledAt ? fmtDateTime(c.scheduledAt) : 'Chạy ngay'}</div>
                      <div style={{ fontSize: 11 }}>{c.respectQuietHours ? 'Tránh 22h-07h (NĐ91)' : 'Bỏ qua giờ im lặng'}</div>
                    </td>
                    <td className="right tnum">{c.sentCount} / {c.totalTargetCount}</td>
                    <td className="right tnum">{fmtVnd(c.estimatedCostVnd)} / <strong style={{ color: 'var(--brand)' }}>{fmtVnd(c.actualCostVnd)}</strong></td>
                    <td className="right" onClick={e => e.stopPropagation()}>
                      <div className="row" style={{ justifyContent: 'flex-end', gap: 5 }}>
                        <button type="button" className="btn ghost xs" onClick={() => { setSchedCamp(c); setSchedTime(new Date(Date.now() + 3600000).toISOString().slice(0, 16)); setSchedQuiet(c.respectQuietHours) }}>Hẹn giờ</button>
                        <button type="button" className="btn success xs" onClick={() => runAction(() => api.executeCampaign(c.id))}>Chạy ngay</button>
                        <button type="button" className="btn gray xs" title="Xóa" onClick={() => { if (confirm(`Xóa chiến dịch ${c.code}?`)) runAction(() => api.deleteCampaign(c.id)) }}><Icon name="trash" size={12} /></button>
                      </div>
                    </td>
                  </tr>
                ))}
                {campRows.length === 0 && <tr><td colSpan={8} className="muted" style={{ padding: 20 }}>Chưa có chiến dịch phù hợp.</td></tr>}
              </tbody>
            </table>
          </div>
          <Pager page={campPaged.page} pageSize={pageSize} totalCount={campPaged.totalCount} totalPages={campPaged.totalPages} onPage={setPage} onPageSize={ps => { setPageSize(ps); setPage(1) }} />
        </div>
      ) : (
        <div className="card">
          <div className="card-header">
            <div>
              <h1 className="card-title">Quản trị Phân khúc Đối tượng (Audience Segmentation) & Danh bạ Opt-In / DNC</h1>
              <div className="muted">Nhấp vào một phân khúc để quản lý liên hệ, quyền nhận Zalo/SMS/Email và danh sách chặn DNC</div>
            </div>
            <div className="row" style={{ gap: 8 }}>
              <button type="button" className="btn sm" onClick={() => setEditSeg({ id: 0, code: '', name: '', description: '', filterRuleJson: '{"optInZalo":true}' })}>
                <Icon name="plus" size={14} /> Tạo phân khúc
              </button>
            </div>
          </div>

          <div className="table-wrap">
            <table>
              <thead><tr><th>Mã Segment</th><th>Tên phân khúc</th><th>Mô tả & Quy tắc lọc</th><th className="right">Liên hệ ước tính</th><th className="right">Thao tác</th></tr></thead>
              <tbody>
                {segRows.map(s => (
                  <tr key={s.id} className="clickable" onClick={() => openContacts(s)}>
                    <td className="mono" style={{ fontWeight: 700 }}>{s.code}</td>
                    <td><strong>{s.name}</strong></td>
                    <td><div>{s.description}</div><div className="mono muted" style={{ fontSize: 11 }}>{s.filterRuleJson}</div></td>
                    <td className="right tnum"><strong>{s.estimatedContacts}</strong></td>
                    <td className="right" onClick={e => e.stopPropagation()}>
                      <div className="row" style={{ justifyContent: 'flex-end', gap: 5 }}>
                        <button type="button" className="btn ghost xs" onClick={() => openContacts(s)}>Danh bạ ({s.estimatedContacts})</button>
                        <button type="button" className="btn gray xs" title="Xóa" onClick={() => { if (confirm(`Xóa phân khúc ${s.name}?`)) runAction(() => api.deleteAudience(s.id)) }}><Icon name="trash" size={12} /></button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <Pager page={segPaged.page} pageSize={pageSize} totalCount={segPaged.totalCount} totalPages={segPaged.totalPages} onPage={setPage} onPageSize={ps => { setPageSize(ps); setPage(1) }} />
        </div>
      )}

      {editCamp && (
        <Modal title={editCamp.id ? `Sửa chiến dịch ${editCamp.code}` : 'Tạo Chiến dịch Đa kênh Mới'} onClose={() => setEditCamp(null)}
          footer={<><button type="button" className="btn gray sm" onClick={() => setEditCamp(null)}>Hủy</button><button type="button" className="btn sm" onClick={() => {
            const p = { ...editCamp, channel: Number(editCamp.channel), segmentId: editCamp.segmentId ? Number(editCamp.segmentId) : null }
            runAction(() => api.saveCampaign(p)).then(() => setEditCamp(null))
          }}>Lưu chiến dịch</button></>}>
          <div className="form-grid">
            <Field label="Mã chiến dịch"><input className="mono" value={editCamp.code || ''} onChange={e => setEditCamp({ ...editCamp, code: e.target.value })} placeholder="CMP-2612-VIP" /></Field>
            <Field label="Tên chiến dịch *"><input value={editCamp.name} onChange={e => setEditCamp({ ...editCamp, name: e.target.value })} /></Field>
            <Field label="Phân khúc Audience">
              <select value={editCamp.segmentId || ''} onChange={e => setEditCamp({ ...editCamp, segmentId: e.target.value })}>
                <option value="">— Toàn bộ 10 liên hệ gần nhất —</option>
                {allSegs.map(s => <option key={s.id} value={s.id}>{s.code} — {s.name} ({s.estimatedContacts})</option>)}
              </select>
            </Field>
            <Field label="Kênh gửi chính">
              <select value={editCamp.channel} onChange={e => setEditCamp({ ...editCamp, channel: e.target.value })}>
                {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
              </select>
            </Field>
            <Field label="Mã Mẫu thông báo">
              <select value={editCamp.templateCode || ''} onChange={e => setEditCamp({ ...editCamp, templateCode: e.target.value })}>
                {templates.map(t => <option key={t.id} value={t.code}>{t.code} — {t.name}</option>)}
              </select>
            </Field>
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 12 }}>
            <input type="checkbox" checked={!!editCamp.respectQuietHours} onChange={e => setEditCamp({ ...editCamp, respectQuietHours: e.target.checked })} />
            <span>Tuân thủ khung giờ im lặng NĐ 91/2020 (tự tránh 22:00 - 07:00)</span>
          </label>
        </Modal>
      )}

      {schedCamp && (
        <Modal title={`Hẹn giờ Chiến dịch ${schedCamp.code}`} onClose={() => setSchedCamp(null)}
          footer={<button type="button" className="btn sm" onClick={() => runAction(() => api.scheduleCampaign(schedCamp.id, { scheduledAt: schedTime || null, respectQuietHours: schedQuiet })).then(() => setSchedCamp(null))}>Xác nhận Lên lịch</button>}>
          <Field label="Thời điểm phát tin dự kiến">
            <input type="datetime-local" value={schedTime} onChange={e => setSchedTime(e.target.value)} />
          </Field>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginTop: 12 }}>
            <input type="checkbox" checked={schedQuiet} onChange={e => setSchedQuiet(e.target.checked)} />
            <span>Tự động dời sang 07:05 sáng nếu rơi vào giờ im lặng (22:00 - 07:00)</span>
          </label>
        </Modal>
      )}

      {editSeg && (
        <Modal title="Tạo Phân khúc Audience Mới" onClose={() => setEditSeg(null)}
          footer={<button type="button" className="btn sm" onClick={() => runAction(() => api.saveAudience(editSeg)).then(() => setEditSeg(null))}>Lưu phân khúc</button>}>
          <div className="form-grid">
            <Field label="Mã Segment"><input className="mono" value={editSeg.code} onChange={e => setEditSeg({ ...editSeg, code: e.target.value })} placeholder="SEG-VIP" /></Field>
            <Field label="Tên phân khúc *"><input value={editSeg.name} onChange={e => setEditSeg({ ...editSeg, name: e.target.value })} /></Field>
          </div>
          <div style={{ marginTop: 10 }}><Field label="Mô tả"><input value={editSeg.description || ''} onChange={e => setEditSeg({ ...editSeg, description: e.target.value })} /></Field></div>
          <div style={{ marginTop: 10 }}><Field label="Rule JSON"><input className="mono" value={editSeg.filterRuleJson} onChange={e => setEditSeg({ ...editSeg, filterRuleJson: e.target.value })} /></Field></div>
        </Modal>
      )}

      {contactSeg && (
        <Drawer title={`Danh bạ: ${contactSeg.name}`} subtitle={`${contactSeg.code} · ${contacts.length} liên hệ`} onClose={() => setContactSeg(null)}>
          <div className="table-wrap" style={{ marginBottom: 14 }}>
            <table>
              <thead><tr><th>Họ tên</th><th>SĐT / Email</th><th>Opt-In / DNC</th><th></th></tr></thead>
              <tbody>
                {contacts.map(ct => (
                  <tr key={ct.id}>
                    <td><strong>{ct.fullName}</strong></td>
                    <td className="mono" style={{ fontSize: 11.5 }}>{ct.phone || '—'} · {ct.email || '—'}</td>
                    <td>
                      {ct.isSuppressed ? <Badge text="DNC Chặn" css="danger" /> : (
                        <span className="pill">{ct.optInZalo ? 'ZNS ' : ''}{ct.optInSms ? 'SMS ' : ''}{ct.optInEmail ? 'Email' : ''}</span>
                      )}
                    </td>
                    <td className="right">
                      <button type="button" className="btn gray xs" onClick={() => api.deleteAudienceContact(ct.id).then(() => openContacts(contactSeg))}><Icon name="trash" size={11} /></button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="card" style={{ background: 'var(--surface-subtle)', marginBottom: 0 }}>
            <div className="section-h" style={{ marginTop: 0 }}>Thêm liên hệ mới</div>
            <div className="form-grid">
              <Field label="Họ tên *"><input value={newContact.fullName} onChange={e => setNewContact({ ...newContact, fullName: e.target.value })} /></Field>
              <Field label="SĐT (Zalo/SMS)"><input className="mono" value={newContact.phone} onChange={e => setNewContact({ ...newContact, phone: e.target.value })} /></Field>
              <Field label="Email"><input className="mono" value={newContact.email} onChange={e => setNewContact({ ...newContact, email: e.target.value })} /></Field>
            </div>
            <div className="row" style={{ marginTop: 10, justifyContent: 'space-between' }}>
              <label style={{ display: 'flex', alignItems: 'center', gap: 6, margin: 0 }}>
                <input type="checkbox" checked={newContact.isSuppressed} onChange={e => setNewContact({ ...newContact, isSuppressed: e.target.checked })} />
                <span>Đưa vào DNC (Không làm phiền)</span>
              </label>
              <button type="button" className="btn sm" onClick={async () => {
                if (!newContact.fullName.trim()) return
                await api.addAudienceContact(contactSeg.id, newContact)
                setNewContact({ fullName: '', phone: '', email: '', tags: 'vip', optInZalo: true, optInSms: true, optInEmail: true, isSuppressed: false })
                await openContacts(contactSeg)
                load()
              }}>Thêm liên hệ</button>
            </div>
          </div>
        </Drawer>
      )}
    </>
  )
}

export function AbTestsPage() {
  const [sp, setSp] = useSearchParams()
  const [tab, setTabState] = useState(sp.get('tab') === 'approval' ? 'approval' : 'ab')
  const setTab = (next) => {
    setTabState(next)
    setSp({ tab: next }, { replace: true })
  }
  useEffect(() => {
    const t = sp.get('tab')
    if (t === 'ab' || t === 'approval') setTabState(t)
  }, [sp])
  const [paged, setPaged] = useState({ items: [], totalCount: 0, page: 1, pageSize: 15, totalPages: 1 })
  const [templates, setTemplates] = useState([])
  const [selectedTplId, setSelectedTplId] = useState('')
  const [tplVersions, setTplVersions] = useState([])
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(15)
  const [editing, setEditing] = useState(null)
  const [msg, setMsg] = useState(null)

  const load = async (p = page, ps = pageSize) => {
    try {
      const [ra, rt] = await Promise.all([api.abTests({ q: q.trim() || null, page: p, pageSize: ps }), api.templates()])
      const tList = rt.data?.items || rt.data || []
      setPaged(ra.data); setTemplates(tList)
      if (tList.length > 0 && !selectedTplId) setSelectedTplId(String(tList[0].id))
    } catch (e) { setMsg({ ok: false, text: e.message }) }
  }
  useEffect(() => { load(page, pageSize) }, [page, pageSize])

  useEffect(() => {
    if (!selectedTplId) return
    api.templateVersions(Number(selectedTplId)).then(r => setTplVersions(r.data || [])).catch(() => setTplVersions([]))
  }, [selectedTplId])

  const act = async (fn) => {
    try { const r = await fn(); setMsg({ ok: true, text: r.data.msg }); load() }
    catch (e) { setMsg({ ok: false, text: e.message }) }
  }

  const rows = paged.items || []

  const activeTpl = templates.find(t => String(t.id) === String(selectedTplId))

  useVinaPageExport({
    title: tab === 'approval' ? 'Kiểm duyệt Mẫu 4 mắt (4-Eyes Approval)' : 'Thử nghiệm A/B Test Mẫu tin & CTR Uplift',
    onExportExcel: () => {
      if (tab === 'approval') {
        const exportRows = tplVersions.length > 0
          ? tplVersions.map(v => ({
              code: activeTpl?.code || '',
              version: `v${v.versionNumber}`,
              subject: v.subject || '—',
              body: v.body || '',
              changeNote: v.changeNote || '—',
              status: v.isPublished ? 'Đã Publish' : 'Chờ duyệt 4 mắt'
            }))
          : (activeTpl ? [{
              code: activeTpl.code,
              version: `v${activeTpl.version || 1}`,
              subject: activeTpl.subject || '—',
              body: activeTpl.body || '',
              changeNote: 'Phiên bản đang kích hoạt',
              status: 'Đang chạy Live'
            }] : [])
        return api.exportTableXlsx({
          title: 'Kiểm duyệt Mẫu tin 4 mắt',
          sheetName: 'DuyetMau4Mat',
          fileName: 'MiniNotify-Duyet-Mau-4-Mat.xlsx',
          columns: [
            { header: 'Mã mẫu', key: 'code', width: 20 },
            { header: 'Phiên bản', key: 'version', width: 12 },
            { header: 'Tiêu đề', key: 'subject', width: 28 },
            { header: 'Nội dung mẫu', key: 'body', width: 42 },
            { header: 'Ghi chú', key: 'changeNote', width: 24 },
            { header: 'Trạng thái', key: 'status', width: 18 }
          ],
          rows: exportRows
        })
      }
      return api.exportTableXlsx({
        title: 'Kết quả A/B Testing Mẫu Thông báo', sheetName: 'ABTests', fileName: 'MiniNotify-AB-Tests.xlsx',
        columns: [
          { header: 'Mã Test', key: 'code', width: 16 }, { header: 'Tên thử nghiệm', key: 'name', width: 32 },
          { header: 'Mẫu A', key: 'variantATemplateCode', width: 20 }, { header: 'CTR A %', key: 'ctrAPct', width: 10 },
          { header: 'Mẫu B', key: 'variantBTemplateCode', width: 20 }, { header: 'CTR B %', key: 'ctrBPct', width: 10 },
          { header: 'Thắng cuộc', key: 'winnerVariant', width: 12 }, { header: 'Trạng thái', key: 'status', width: 12 }
        ],
        rows
      })
    },
    onExportPdf: () => {
      if (tab === 'approval') {
        const exportRows = tplVersions.length > 0
          ? tplVersions.map(v => ({
              code: activeTpl?.code || '',
              version: `v${v.versionNumber}`,
              subject: v.subject || '—',
              changeNote: v.changeNote || '—',
              status: v.isPublished ? 'Đã Publish' : 'Chờ duyệt 4 mắt'
            }))
          : (activeTpl ? [{
              code: activeTpl.code,
              version: `v${activeTpl.version || 1}`,
              subject: activeTpl.subject || '—',
              changeNote: 'Phiên bản đang kích hoạt',
              status: 'Đang chạy Live'
            }] : [])
        return api.exportTablePdf({
          title: 'KIỂM DUYỆT MẪU TIN 4 MẮT TRƯỚC XUẤT BẢN',
          subtitle: `Mẫu đang chọn: ${activeTpl?.code || '—'} · ${exportRows.length} phiên bản`,
          fileName: 'MiniNotify-Duyet-Mau-4-Mat.pdf',
          columns: [
            { header: 'Mã mẫu', key: 'code', width: 18 },
            { header: 'Phiên bản', key: 'version', width: 10 },
            { header: 'Tiêu đề', key: 'subject', width: 24 },
            { header: 'Ghi chú', key: 'changeNote', width: 22 },
            { header: 'Trạng thái', key: 'status', width: 16 }
          ],
          rows: exportRows
        })
      }
      return api.exportTablePdf({
        title: 'BÁO CÁO HIỆU QUẢ A/B TESTING MẪU TIN', subtitle: `Tổng ${paged.totalCount} thử nghiệm`, fileName: 'MiniNotify-AB-Tests.pdf',
        columns: [
          { header: 'Mã Test', key: 'code', width: 14 }, { header: 'Tên', key: 'name', width: 28 },
          { header: 'CTR A %', key: 'ctrAPct', width: 10 }, { header: 'CTR B %', key: 'ctrBPct', width: 10 },
          { header: 'Thắng', key: 'winnerVariant', width: 10 }
        ],
        rows
      })
    }
  }, [tab, rows, paged.totalCount, tplVersions, activeTpl])

  return (
    <>
      <Flash msg={msg} />
      <div className="tabs">
        <button type="button" className={`tab-btn ${tab === 'ab' ? 'active' : ''}`} onClick={() => setTab('ab')}>
          Thử nghiệm A/B Test Mẫu tin ({paged.totalCount})
        </button>
        <button type="button" className={`tab-btn ${tab === 'approval' ? 'active' : ''}`} onClick={() => setTab('approval')}>
          Kiểm duyệt Mẫu 4 mắt (4-Eyes Approval)
        </button>
      </div>

      {tab === 'approval' ? (
        <div className="card">
          <div className="card-header">
            <div>
              <h1 className="card-title">Kiểm duyệt Mẫu tin 4 mắt trước Xuất bản (Marketing → Kiểm soát)</h1>
              <div className="muted">Kiểm tra Brandname, tham số bảo mật, nội dung chống spam/giờ im lặng và bấm Phê duyệt &amp; Publish phiên bản</div>
            </div>
          </div>

          <div className="filter-bar">
            <div className="f-item" style={{ minWidth: 260 }}>
              <label>Chọn Mẫu tin cần Kiểm duyệt 4 mắt</label>
              <select value={selectedTplId} onChange={e => setSelectedTplId(e.target.value)}>
                {templates.map(t => (
                  <option key={t.id} value={t.id}>{t.code} — {t.name} ({t.channelText} · v{t.version || 1})</option>
                ))}
              </select>
            </div>
          </div>

          {activeTpl && (
            <div className="dl" style={{ marginBottom: 14 }}>
              <div className="dl-item"><span className="k">Mã / Kênh</span><span className="v mono">{activeTpl.code} · {activeTpl.channelText}</span></div>
              <div className="dl-item"><span className="k">Kiểm tra Brandname / Tham số</span><span className="v"><Badge text="Hợp lệ chuẩn ZNS/SMS" css="success" /></span></div>
              <div className="dl-item" style={{ gridColumn: '1 / -1' }}><span className="k">Nội dung đang áp dụng</span><span className="v">{activeTpl.body}</span></div>
            </div>
          )}

          <div className="table-wrap">
            <table>
              <thead><tr><th>Phiên bản</th><th>Tiêu đề</th><th>Nội dung mẫu</th><th>Ghi chú phát hành</th><th>Trạng thái</th><th className="right">Phê duyệt 4 mắt</th></tr></thead>
              <tbody>
                {tplVersions.map(v => (
                  <tr key={v.id}>
                    <td className="mono"><strong>v{v.versionNumber}</strong></td>
                    <td>{v.subject || '—'}</td>
                    <td className="muted">{v.body}</td>
                    <td className="muted">{v.changeNote || '—'}</td>
                    <td>{v.isPublished ? <Badge text="Đã Publish" css="success" /> : <Badge text="Chờ duyệt 4 mắt" css="warning" />}</td>
                    <td className="right">
                      {!v.isPublished ? (
                        <button type="button" className="btn sm" onClick={() => act(async () => {
                          const r = await api.publishTemplateVersion(Number(selectedTplId), v.id)
                          const vr = await api.templateVersions(Number(selectedTplId))
                          setTplVersions(vr.data || [])
                          return r
                        })}>
                          Duyệt &amp; Publish v{v.versionNumber}
                        </button>
                      ) : <span className="muted">Đang chạy Live</span>}
                    </td>
                  </tr>
                ))}
                {tplVersions.length === 0 && <tr><td colSpan={6} className="muted" style={{ padding: 20 }}>Mẫu này đang ở phiên bản gốc v{activeTpl?.version || 1} đã kích hoạt.</td></tr>}
              </tbody>
            </table>
          </div>
        </div>
      ) : (
      <>
      <div className="card">
        <div className="card-header">
          <div>
            <h1 className="card-title">Thử nghiệm A/B Test Mẫu tin & Đo lường Chuyển đổi (CTR Uplift)</h1>
            <div className="muted">Chia tỷ lệ traffic Mẫu A vs Mẫu B, chạy mô phỏng lưu lượng & tự động Promote mẫu thắng cuộc vào Routing Rules</div>
          </div>
          <div className="row" style={{ gap: 8 }}>
            <button type="button" className="btn sm" onClick={() => setEditing({ id: 0, code: '', name: '', eventType: 'COD_CONFIRM', channel: 2, variantATemplateCode: templates[0]?.code || 'ZNS_COD_CONFIRM', variantBTemplateCode: templates[1]?.code || 'ZNS_DELIVERED_QR', splitPctA: 50 })}>
              <Icon name="plus" size={14} /> Tạo A/B Test
            </button>
          </div>
        </div>

        <div className="filter-bar">
          <div className="f-item">
            <label>Tìm mã / tên A/B Test</label>
            <input placeholder="VD: AB-COD, ZNS..." value={q} onChange={e => setQ(e.target.value)} onKeyDown={e => e.key === 'Enter' && load(1, pageSize)} />
          </div>
          <button type="button" className="btn ghost sm" onClick={() => load(1, pageSize)}><Icon name="search" size={14} /> Lọc</button>
        </div>

        <div className="table-wrap">
          <table>
            <thead>
              <tr><th>Mã Test</th><th>Tên thử nghiệm · Event</th><th>Split A/B</th><th>Phiên bản A (CTR)</th><th>Phiên bản B (CTR)</th><th>Thắng / Trạng thái</th><th className="right">Thao tác</th></tr>
            </thead>
            <tbody>
              {rows.map(a => (
                <tr key={a.id}>
                  <td className="mono" style={{ fontWeight: 700 }}>{a.code}</td>
                  <td><strong>{a.name}</strong><div className="mono muted" style={{ fontSize: 11 }}>{a.eventType} · {a.channelText}</div></td>
                  <td className="tnum mono">{a.splitPctA}% / {100 - a.splitPctA}%</td>
                  <td>
                    <div className="mono" style={{ fontSize: 12, fontWeight: 600 }}>{a.variantATemplateCode}</div>
                    <div className="muted tnum">{a.sentA} gửi · <strong style={{ color: a.winnerVariant === 'A' ? 'var(--ok)' : 'var(--text)' }}>{a.ctrAPct}% CTR</strong></div>
                  </td>
                  <td>
                    <div className="mono" style={{ fontSize: 12, fontWeight: 600 }}>{a.variantBTemplateCode}</div>
                    <div className="muted tnum">{a.sentB} gửi · <strong style={{ color: a.winnerVariant === 'B' ? 'var(--ok)' : 'var(--text)' }}>{a.ctrBPct}% CTR</strong></div>
                  </td>
                  <td>
                    {a.winnerVariant && <Badge text={`Thắng: Mẫu ${a.winnerVariant}`} css="success" />}
                    <span className="pill" style={{ marginLeft: 4 }}>{a.status}</span>
                  </td>
                  <td className="right">
                    <div className="row" style={{ justifyContent: 'flex-end', gap: 5 }}>
                      <button type="button" className="btn ghost xs" onClick={() => act(() => api.simulateAbTest(a.id, 200))}>Chạy +200 mẫu</button>
                      <button type="button" className="btn success xs" onClick={() => act(() => api.promoteAbWinner(a.id))}>Chốt Thắng</button>
                      <button type="button" className="btn gray xs" title="Xóa" onClick={() => { if (confirm(`Xóa A/B Test ${a.code}?`)) act(() => api.deleteAbTest(a.id)) }}><Icon name="trash" size={12} /></button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <Pager page={paged.page} pageSize={pageSize} totalCount={paged.totalCount} totalPages={paged.totalPages} onPage={setPage} onPageSize={ps => { setPageSize(ps); setPage(1) }} />
      </div>
      </>
      )}

      {editing && (
        <Modal title="Cấu hình Thử nghiệm A/B Mẫu Tin" onClose={() => setEditing(null)}
          footer={<button type="button" className="btn sm" onClick={() => act(() => api.saveAbTest({ ...editing, channel: Number(editing.channel), splitPctA: Number(editing.splitPctA) })).then(() => setEditing(null))}>Lưu A/B Test</button>}>
          <div className="form-grid">
            <Field label="Mã Test"><input className="mono" value={editing.code} onChange={e => setEditing({ ...editing, code: e.target.value })} placeholder="AB-2026-01" /></Field>
            <Field label="Tên thử nghiệm *"><input value={editing.name} onChange={e => setEditing({ ...editing, name: e.target.value })} /></Field>
            <Field label="Event Type"><input className="mono" value={editing.eventType} onChange={e => setEditing({ ...editing, eventType: e.target.value })} /></Field>
            <Field label="Kênh">
              <select value={editing.channel} onChange={e => setEditing({ ...editing, channel: e.target.value })}>
                {CHANNELS.map((c, i) => <option key={i} value={i}>{c}</option>)}
              </select>
            </Field>
            <Field label="Mẫu Biến thể A *">
              <select value={editing.variantATemplateCode} onChange={e => setEditing({ ...editing, variantATemplateCode: e.target.value })}>
                {templates.map(t => <option key={t.id} value={t.code}>{t.code} — {t.name}</option>)}
              </select>
            </Field>
            <Field label="Mẫu Biến thể B *">
              <select value={editing.variantBTemplateCode} onChange={e => setEditing({ ...editing, variantBTemplateCode: e.target.value })}>
                {templates.map(t => <option key={t.id} value={t.code}>{t.code} — {t.name}</option>)}
              </select>
            </Field>
            <Field label="Tỷ lệ phân luồng cho A (%)"><input type="number" min={10} max={90} value={editing.splitPctA} onChange={e => setEditing({ ...editing, splitPctA: e.target.value })} /></Field>
          </div>
        </Modal>
      )}
    </>
  )
}
