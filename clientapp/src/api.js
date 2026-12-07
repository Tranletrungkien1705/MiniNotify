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
  if (!res.ok) throw new Error(data?.error || `Lỗi ${res.status}`)
  return { data, cache: res.headers.get('X-Cache') }
}

export async function downloadBlob(path, fallbackName, opts = {}) {
  const url = path.startsWith('/api/') ? path : base + path
  const res = await fetch(url, {
    credentials: 'same-origin',
    method: opts.method || 'GET',
    headers: opts.body ? { 'Content-Type': 'application/json', ...(opts.headers || {}) } : opts.headers,
    body: opts.body ? JSON.stringify(opts.body) : undefined
  })
  if (!res.ok) {
    const txt = await res.text().catch(() => '')
    throw new Error(txt || `Lỗi xuất tệp (${res.status})`)
  }
  const blob = await res.blob()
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
  templates: () => req('/templates'),
  saveTemplate: (b) => req('/templates', { method: 'POST', body: b }),
  notifications: (status, channel) => req(`/notifications?${status != null ? `status=${status}&` : ''}${channel != null ? `channel=${channel}` : ''}`),
  send: (b) => req('/send', { method: 'POST', body: b }),
  sendTemplate: (b) => req('/send-template', { method: 'POST', body: b }),
  sendBatch: (b) => req('/send-batch', { method: 'POST', body: b }),
  retry: (id) => req(`/notifications/${id}/retry`, { method: 'POST' }),
  delivered: (id) => req(`/notifications/${id}/delivered`, { method: 'POST' }),
  exportNotificationsXlsx: (status, channel) => {
    const sp = new URLSearchParams()
    if (status != null && status !== '') sp.set('status', status)
    if (channel != null && channel !== '') sp.set('channel', channel)
    const q = sp.toString()
    return downloadBlob(`/export/notifications.xlsx${q ? '?' + q : ''}`, 'thong-bao-da-kenh.xlsx')
  },
  exportNotificationsPdf: (status, channel) => {
    const sp = new URLSearchParams()
    if (status != null && status !== '') sp.set('status', status)
    if (channel != null && channel !== '') sp.set('channel', channel)
    const q = sp.toString()
    return downloadBlob(`/export/notifications.pdf${q ? '?' + q : ''}`, 'bao-cao-thong-bao.pdf')
  },
  exportTableXlsx: (payload) => downloadBlob('/export/table.xlsx', payload?.fileName || 'du-lieu.xlsx', { method: 'POST', body: payload }),
  exportTablePdf: (payload) => downloadBlob('/export/table.pdf', payload?.fileName || 'bao-cao.pdf', { method: 'POST', body: payload })
}

export const fmtDateTime = (s) => s ? new Date(s).toLocaleString('vi-VN') : '—'
export const CHANNELS = ['Email', 'SMS', 'Zalo', 'Push', 'Webhook']
export const NSTATUS = ['Chờ gửi', 'Đã gửi', 'Đã nhận', 'Thất bại']
export const parseLogs = (json) => { try { return JSON.parse(json || '[]') } catch { return [] } }
