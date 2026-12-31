const base = '/api/v1'

async function req(path, opts = {}) {
  const res = await fetch(base + path, {
    headers: { 'Content-Type': 'application/json' },
    credentials: 'same-origin',
    ...opts,
    body: opts.body ? JSON.stringify(opts.body) : undefined
  })
  const text = await res.text()
  let data = null
  try { data = text ? JSON.parse(text) : null } catch { data = { error: text } }
  if (!res.ok) throw new Error(data?.error || data?.msg || `Lỗi ${res.status}`)
  return { data, cache: res.headers.get('X-Cache') }
}

function qs(params = {}) {
  const sp = new URLSearchParams()
  Object.entries(params).forEach(([k, v]) => {
    if (v !== null && v !== undefined && v !== '') sp.set(k, String(v))
  })
  const s = sp.toString()
  return s ? `?${s}` : ''
}

export async function downloadBlob(path, fallbackName, opts = {}) {
  const isCurrent = typeof opts.isCurrent === 'function' ? opts.isCurrent : null
  const requireOwner = () => { if (isCurrent && !isCurrent()) throw new Error('Màn hình hoặc bộ lọc đã thay đổi; không xuất tệp cũ.') }
  requireOwner()
  const url = path.startsWith('/api/') ? path : base + path
  const res = await fetch(url, {
    credentials: 'same-origin',
    method: opts.method || 'GET',
    ...(isCurrent ? { _vcRefreshRetried: true, redirect: 'error' } : {}),
    headers: opts.body ? { 'Content-Type': 'application/json', ...(opts.headers || {}) } : opts.headers,
    body: opts.body ? JSON.stringify(opts.body) : undefined
  })
  requireOwner()
  if (!res.ok) {
    const txt = await res.text().catch(() => '')
    throw new Error(txt || `Lỗi xuất tệp (${res.status})`)
  }
  const blob = await res.blob()
  requireOwner()
  if (isCurrent && /\.(?:pdf|xlsx)$/i.test(fallbackName)) {
    const bytes = new Uint8Array(await blob.slice(0, 5).arrayBuffer())
    const pdf = bytes[0] === 37 && bytes[1] === 80 && bytes[2] === 68 && bytes[3] === 70 && bytes[4] === 45
    const zip = bytes[0] === 80 && bytes[1] === 75 && bytes[2] === 3 && bytes[3] === 4
    if (/\.pdf$/i.test(fallbackName) ? !pdf : !zip) throw new Error('Tệp trả về không đúng định dạng xuất yêu cầu.')
    requireOwner()
  }
  const cd = res.headers.get('Content-Disposition') || ''
  const m = /filename\*=UTF-8''([^;]+)|filename="?([^";]+)"?/i.exec(cd)
  const fileName = m ? decodeURIComponent(m[1] || m[2]) : fallbackName
  const objUrl = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = objUrl
  a.download = fileName
  document.body.appendChild(a)
  a.click()
  document.body.removeChild(a)
  setTimeout(() => URL.revokeObjectURL(objUrl), 1500)
}

export const api = {
  dashboard: () => req('/dashboard'),
  notifyBi: () => req('/reports/notify-bi'),

  templates: (p = {}) => req(`/templates${qs(p)}`),
  saveTemplate: (b) => b.id > 0
    ? req(`/templates/${b.id}`, { method: 'PUT', body: b })
    : req('/templates', { method: 'POST', body: b }),
  deleteTemplate: (id) => req(`/templates/${id}`, { method: 'DELETE' }),
  templateVersions: (id) => req(`/templates/${id}/versions`),
  publishTemplateVersion: (id, versionId) => req(`/templates/${id}/versions/${versionId}/publish`, { method: 'POST' }),
  previewTemplate: (id, b) => id > 0
    ? req(`/templates/${id}/preview`, { method: 'POST', body: b })
    : req('/templates/preview', { method: 'POST', body: b }),

  notifications: (p = {}, opts = undefined) => req(`/notifications${qs(p)}`, opts?.cache === 'no-store' ? { cache: 'no-store' } : {}),
  deleteNotification: (id, opts = undefined) => req(`/notifications/${id}`, { method: 'DELETE', ...(opts?.confirmed === true ? { _vcRefreshRetried: true, redirect: 'error' } : {}) }),
  retry: (id, opts = undefined) => req(`/notifications/${id}/retry`, { method: 'POST', ...(opts?.confirmed === true ? { _vcRefreshRetried: true, redirect: 'error' } : {}) }),
  delivered: (id, opts = undefined) => req(`/notifications/${id}/delivered`, { method: 'POST', ...(opts?.confirmed === true ? { _vcRefreshRetried: true, redirect: 'error' } : {}) }),

  send: (b) => req('/send', { method: 'POST', body: b }),
  sendTemplate: (b) => req('/send-template', { method: 'POST', body: b }),
  sendBatch: (b) => req('/send-batch', { method: 'POST', body: b }),
  sendSmart: (b) => req('/send-smart', { method: 'POST', body: b }),

  dlq: (p = {}) => req(`/dlq${qs(p)}`),
  requeueDlq: (id, b) => req(`/dlq/${id}/requeue`, { method: 'POST', body: b }),
  bulkRetryDlq: (ids) => req('/dlq/bulk-retry', { method: 'POST', body: { ids } }),
  resolveDlq: (id, note) => req(`/dlq/${id}/resolve`, { method: 'POST', body: { note } }),

  routingRules: (p = {}) => req(`/routing-rules${qs(p)}`),
  saveRoutingRule: (b) => b.id > 0
    ? req(`/routing-rules/${b.id}`, { method: 'PUT', body: b })
    : req('/routing-rules', { method: 'POST', body: b }),
  deleteRoutingRule: (id) => req(`/routing-rules/${id}`, { method: 'DELETE' }),

  orgs: (p = {}) => req(`/orgs${qs(p)}`),
  createOrg: (b) => req('/orgs', { method: 'POST', body: b }),
  updateOrg: (id, b) => req(`/orgs/${id}`, { method: 'PUT', body: b }),
  deleteOrg: (id) => req(`/orgs/${id}`, { method: 'DELETE' }),
  switchOrg: (id) => req(`/orgs/${id}/switch`, { method: 'POST' }),
  rotateOrgKey: (id) => req(`/orgs/${id}/rotate-key`, { method: 'POST' }),

  // Wave 2-3: Audiences, Campaigns, A/B Testing, Provider SLA, Webhooks
  audiences: (p = {}) => req(`/audiences${qs(p)}`),
  saveAudience: (b) => req('/audiences', { method: 'POST', body: b }),
  deleteAudience: (id) => req(`/audiences/${id}`, { method: 'DELETE' }),
  audienceContacts: (id, q) => req(`/audiences/${id}/contacts${qs({ q })}`),
  addAudienceContact: (id, b) => req(`/audiences/${id}/contacts`, { method: 'POST', body: b }),
  deleteAudienceContact: (contactId) => req(`/audiences/contacts/${contactId}`, { method: 'DELETE' }),

  campaigns: (p = {}) => req(`/campaigns${qs(p)}`),
  saveCampaign: (b) => req('/campaigns', { method: 'POST', body: b }),
  scheduleCampaign: (id, b) => req(`/campaigns/${id}/schedule`, { method: 'POST', body: b }),
  executeCampaign: (id) => req(`/campaigns/${id}/execute`, { method: 'POST' }),
  pauseCampaign: (id) => req(`/campaigns/${id}/pause`, { method: 'POST' }),
  cancelCampaign: (id) => req(`/campaigns/${id}/cancel`, { method: 'POST' }),
  deleteCampaign: (id) => req(`/campaigns/${id}`, { method: 'DELETE' }),

  abTests: (p = {}) => req(`/ab-tests${qs(p)}`),
  saveAbTest: (b) => req('/ab-tests', { method: 'POST', body: b }),
  simulateAbTest: (id, sampleCount = 200) => req(`/ab-tests/${id}/simulate-run`, { method: 'POST', body: { sampleCount } }),
  promoteAbWinner: (id) => req(`/ab-tests/${id}/promote-winner`, { method: 'POST' }),
  deleteAbTest: (id) => req(`/ab-tests/${id}`, { method: 'DELETE' }),

  providersHealth: () => req('/providers/health'),
  tripProvider: (code, reason) => req(`/providers/${encodeURIComponent(code)}/trip`, { method: 'POST', body: { reason } }),
  resetProvider: (code) => req(`/providers/${encodeURIComponent(code)}/reset`, { method: 'POST' }),
  probeProvider: (code) => req(`/providers/${encodeURIComponent(code)}/probe`, { method: 'POST' }),

  webhookLogs: (p = {}) => req(`/webhooks/logs${qs(p)}`),
  verifyWebhook: (b) => req('/webhooks/verify', { method: 'POST', body: b }),
  dispatchWebhook: (b) => req('/webhooks/dispatch', { method: 'POST', body: b }),
  replayWebhook: (id) => req(`/webhooks/${id}/replay`, { method: 'POST' }),

  exportNotificationsXlsx: (status, channel, opts = undefined) =>
    downloadBlob(`/export/notifications.xlsx${qs({ status, channel })}`, 'thong-bao-da-kenh.xlsx', typeof opts?.isCurrent === 'function' ? { isCurrent: opts.isCurrent } : {}),
  exportNotificationsPdf: (status, channel, opts = undefined) =>
    downloadBlob(`/export/notifications.pdf${qs({ status, channel })}`, 'bao-cao-thong-bao.pdf', typeof opts?.isCurrent === 'function' ? { isCurrent: opts.isCurrent } : {}),
  exportBiXlsx: () => downloadBlob('/export/bi.xlsx', 'MiniNotify-BI.xlsx'),
  exportBiPdf: () => downloadBlob('/export/bi.pdf', 'MiniNotify-BI.pdf'),
  exportTableXlsx: (payload) => downloadBlob('/export/table.xlsx', payload?.fileName || 'du-lieu.xlsx', { method: 'POST', body: payload }),
  exportTablePdf: (payload) => downloadBlob('/export/table.pdf', payload?.fileName || 'bao-cao.pdf', { method: 'POST', body: payload })
}

/** Giá trị cho ô chọn ngày giờ, theo giờ của máy người dùng (toISOString trả giờ UTC, lệch 7 tiếng). */
export const localInput = (d) => new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16)
export const canRunCampaign = (c) => ['Draft', 'Scheduled', 'Paused'].includes(c?.status)
export const CAMPAIGN_STATUS = { Draft: 'Bản nháp', Scheduled: 'Đã hẹn giờ', Running: 'Đang chạy', Paused: 'Tạm dừng', Completed: 'Hoàn tất', Cancelled: 'Đã hủy' }

export async function uploadMedia(file) {
  const form = new FormData()
  form.append('file', file)
  const res = await fetch('/api/v1/vina-media/upload', { method: 'POST', credentials: 'same-origin', body: form })
  const data = await res.json().catch(() => null)
  if (!res.ok || !data?.url) throw new Error(data?.message || `Không tải được tệp lên (lỗi ${res.status})`)
  return data.url
}

export const fmtDateTime = (s) => s ? new Date(s).toLocaleString('vi-VN') : '—'
export const fmtVnd = (n) => `${Number(n || 0).toLocaleString('vi-VN')}đ`
export const CHANNELS = ['Email', 'SMS', 'Zalo', 'Push', 'Webhook']
export const NSTATUS = ['Chờ gửi', 'Đã gửi', 'Đã nhận', 'Thất bại']
export const parseLogs = (json) => { try { return JSON.parse(json || '[]') } catch { return [] } }
