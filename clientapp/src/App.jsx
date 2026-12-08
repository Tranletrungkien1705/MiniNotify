import React, { useEffect, useMemo, useState } from 'react'
import { Routes, Route, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { api } from './api'
import { Icon, Modal } from './components/Ui'
import { VinaWorkflowMap, VinaCopilotDrawer, VinaConsentCheckbox, submitVinaConsent } from './vinacore-ui/index.js'
import { Dashboard, BiReports } from './pages/DashboardAndBi'
import { Notifications, DlqWorkbench } from './pages/NotificationsAndDlq'
import { Templates, RoutingRules } from './pages/TemplatesAndRouting'
import { Send, Orgs } from './pages/SendAndOrgs'
import { CampaignsPage, AbTestsPage } from './pages/CampaignsAndAbPage'
import { ProvidersPage, WebhooksPage } from './pages/ProvidersAndWebhooksPage'

const MODULES = [
  {
    key: 'overview', label: 'Tổng quan & BI', icon: 'dash', path: '/',
    match: (p) => p === '/' || p.startsWith('/reports'),
    subs: [
      { to: '/', label: 'Tổng quan Luồng Omnichannel', icon: 'dash', end: true, group: 'Tầng 4 · BI & OTP SLA (B7)' },
      { to: '/reports', label: 'B7 · Phễu Giao tin, SLA & Cước', icon: 'bar', group: 'Tầng 4 · BI & OTP SLA (B7)' }
    ]
  },
  {
    key: 'catalog', label: 'Tổ chức & Mẫu tin', icon: 'tpl', path: '/providers',
    match: (p) => p.startsWith('/providers') || p.startsWith('/templates') || p.startsWith('/masters'),
    subs: [
      { to: '/providers', label: 'B1 · Tổ chức & NCC ZNS/SMS/Email', icon: 'shield', group: 'Tầng 1 · Hạ tầng & Mẫu tin (B1–B2)' },
      { to: '/templates', label: 'B2 · Soạn Mẫu & Bảng giá Cước', icon: 'tpl', group: 'Tầng 1 · Hạ tầng & Mẫu tin (B1–B2)' },
      { to: '/masters/orgs', label: 'Quản trị Tenant & API Keys', icon: 'org', group: 'Tầng 1 · Hạ tầng & Mẫu tin (B1–B2)' }
    ]
  },
  {
    key: 'ops', label: 'Duyệt Mẫu & Outbox', icon: 'send', path: '/campaigns',
    match: (p) => p.startsWith('/ab-tests') || p.startsWith('/campaigns') || p.startsWith('/send') || p.startsWith('/notifications'),
    subs: [
      { to: '/ab-tests', label: 'B3 · Duyệt Mẫu 4 mắt & A/B Test', icon: 'flask', group: 'Tầng 2 · Kiểm soát & Outbox (B3–B4)' },
      { to: '/campaigns', label: 'B4 · Chiến dịch & Audience', icon: 'clock', group: 'Tầng 2 · Kiểm soát & Outbox (B3–B4)' },
      { to: '/send', label: 'Gửi Smart Routing & Batch', icon: 'send', group: 'Tầng 2 · Kiểm soát & Outbox (B3–B4)' },
      { to: '/notifications', label: 'Nhật ký Hàng đợi Outbox', icon: 'list', group: 'Tầng 2 · Kiểm soát & Outbox (B3–B4)' }
    ]
  },
  {
    key: 'control', label: 'Fallback & DLQ', icon: 'dlq', path: '/dlq',
    match: (p) => p.startsWith('/routing') || p.startsWith('/dlq') || p.startsWith('/webhooks'),
    subs: [
      { to: '/routing', label: 'B5 · Auto-Fallback ZNS→SMS', icon: 'route', group: 'Tầng 3 · Định tuyến, DLQ & Cước (B5–B6)' },
      { to: '/dlq', label: 'B6 · Hàng đợi Lỗi DLQ & Đối soát', icon: 'dlq', group: 'Tầng 3 · Định tuyến, DLQ & Cước (B5–B6)' },
      { to: '/webhooks', label: 'Webhook HMAC-SHA256 & Replay', icon: 'hook', group: 'Tầng 3 · Định tuyến, DLQ & Cước (B5–B6)' }
    ]
  }
]

const SIDEBAR_TIERS = [
  ...MODULES[1].subs,
  ...MODULES[2].subs,
  ...MODULES[3].subs,
  ...MODULES[0].subs
]

const ALL_SUBS = MODULES.flatMap(m => m.subs)

function Layout({ orgState }) {
  const loc = useLocation()
  const nav = useNavigate()
  const [collapsed, setCollapsed] = useState(false)
  const [mobileNavOpen, setMobileNavOpen] = useState(false)
  const [subFilter, setSubFilter] = useState('')
  const [cmdOpen, setCmdOpen] = useState(false)
  const [cmdQ, setCmdQ] = useState('')
  const [notifyRole, setNotifyRole] = useState('Vận hành ZNS/SMS/Email')
  const [consentOpen, setConsentOpen] = useState(false)
  const [consentEmail, setConsentEmail] = useState('ops@mininotify.vn')
  const [consentName, setConsentName] = useState('Vận hành Thông báo MiniNotify')
  const [consentVal, setConsentVal] = useState({ consentProfileAndLogin: false, consentPreferencesAndAiHistory: true })
  const [consentMsg, setConsentMsg] = useState('')

  const syncWorkspaceRole = async (nextRole) => {
    setNotifyRole(nextRole)
    await fetch('/api/v1/auth/workspace-session', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      credentials: 'same-origin',
      body: JSON.stringify({ role: nextRole, fullName: consentName, email: consentEmail })
    }).catch(() => {})
  }

  useEffect(() => { syncWorkspaceRole(notifyRole) }, [])

  useEffect(() => { setMobileNavOpen(false) }, [loc.pathname])

  const activeMod = useMemo(() => MODULES.find(m => m.match(loc.pathname)) || MODULES[0], [loc.pathname])
  const activeSub = useMemo(() => ALL_SUBS.find(s => loc.pathname === s.to || (s.to !== '/' && loc.pathname.startsWith(s.to))) || activeMod.subs[0], [activeMod, loc.pathname])

  useEffect(() => {
    const h = (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault(); setCmdOpen(o => !o); setCmdQ('')
      } else if (e.key === 'Escape') {
        setCmdOpen(false)
      }
    }
    window.addEventListener('keydown', h)
    return () => window.removeEventListener('keydown', h)
  }, [])

  const cmdItems = useMemo(() => {
    const all = [
      { label: 'Bảng điều khiển gửi thông báo', cat: 'Tổng quan', to: '/' },
      { label: 'Báo cáo Delivery Rate & Cost BI', cat: 'BI Report', to: '/reports' },
      { label: 'Chiến dịch Đa kênh & Phân khúc Audience', cat: 'Chiến dịch', to: '/campaigns' },
      { label: 'Thử nghiệm A/B Mẫu tin & Conversion Uplift', cat: 'Tối ưu hóa', to: '/ab-tests' },
      { label: 'Sức khỏe Nhà cung cấp SLA & Circuit Breaker', cat: 'Hạ tầng', to: '/providers' },
      { label: 'Webhook HMAC-SHA256 Verify & Replay Studio', cat: 'Tích hợp', to: '/webhooks' },
      { label: 'Nhật ký thông báo & Retry Logs', cat: 'Vận hành', to: '/notifications' },
      { label: 'Dead-Letter Queue (DLQ) Workbench', cat: 'Vận hành', to: '/dlq' },
      { label: 'Gửi thông minh Smart Routing (ZNS → SMS → Email)', cat: 'Vận hành', to: '/send' },
      { label: 'Gửi hàng loạt (Audience Batch)', cat: 'Vận hành', to: '/send?mode=batch' },
      { label: 'Mẫu thông báo, Phiên bản & Variable Tester', cat: 'Master Data', to: '/templates' },
      { label: 'Luật định tuyến & Auto-Fallback', cat: 'Master Data', to: '/routing' },
      { label: 'Quản trị Tổ chức (Multi-Tenant) & API Keys', cat: 'Master Data', to: '/masters/orgs' }
    ]
    const q = cmdQ.trim().toLowerCase()
    return q ? all.filter(x => x.label.toLowerCase().includes(q) || x.cat.toLowerCase().includes(q)) : all
  }, [cmdQ])

  const filteredSubs = SIDEBAR_TIERS.filter(s => !subFilter || `${s.label} ${s.group}`.toLowerCase().includes(subFilter.toLowerCase()))

  const handleOrgSwitch = async (id) => {
    await api.switchOrg(id)
    window.location.reload()
  }

  return (
    <div className="vc-shell">
      <header className="vc-topbar">
        <button type="button" className="mobile-menu-btn" aria-label="Mở menu" onClick={() => setMobileNavOpen(o => !o)}>
          <Icon name="menu" size={20} />
        </button>
        <div className="vc-brand" onClick={() => nav('/')}>
          <div className="vc-brand-mark"><Icon name="brand" size={18} /></div>
          <div>
            <div className="vc-brand-name">MiniNotify</div>
            <div className="vc-brand-sub">Omnichannel Hub</div>
          </div>
        </div>

        <nav className="vc-top-tabs" aria-label="Phân hệ chính">
          {MODULES.map(m => (
            <button key={m.key} type="button" className={`vc-top-tab ${activeMod.key === m.key ? 'active' : ''}`} onClick={() => nav(m.path)}>
              <Icon name={m.icon} size={15} />
              <span>{m.label}</span>
            </button>
          ))}
        </nav>

        <div className="vc-top-right">
          {orgState.items?.length > 0 && (
            <select
              aria-label="Chuyển tổ chức"
              className="vc-org-select"
              value={orgState.currentOrgId || ''}
              onChange={e => handleOrgSwitch(e.target.value)}
            >
              {orgState.items.map(o => <option key={o.id} value={o.id}>{o.name}</option>)}
            </select>
          )}
          <button type="button" className="vc-top-btn" onClick={() => api.exportNotificationsXlsx().catch(e => alert(e.message))}>
            <Icon name="excel" size={13} /> <span>Xuất Excel (.xlsx)</span>
          </button>
          <button type="button" className="vc-top-btn" onClick={() => api.exportNotificationsPdf().catch(e => alert(e.message))}>
            <Icon name="pdf" size={13} /> <span>In / Tải PDF</span>
          </button>
          <button type="button" className="vc-top-btn" onClick={() => { setCmdOpen(true); setCmdQ('') }}>
            <Icon name="search" size={13} /> <span className="vc-kbd">Ctrl+K</span>
          </button>
        </div>
      </header>

      <div className="vc-body">
        {mobileNavOpen && <div className="mobile-nav-backdrop" onClick={() => setMobileNavOpen(false)} />}
        <aside className={`vc-sidebar ${collapsed ? 'collapsed' : ''} ${mobileNavOpen ? 'mobile-open' : ''}`}>
          <div className="vc-sidebar-head">
            <span className="vc-sidebar-title">Danh mục & Nghiệp vụ</span>
            <button type="button" className="vc-collapse-btn" onClick={() => setCollapsed(c => !c)} aria-label="Thu gọn menu">
              <Icon name="menu" size={15} />
            </button>
          </div>
          <div className="vc-sidebar-search">
            <input placeholder="Lọc chức năng..." value={subFilter} onChange={e => setSubFilter(e.target.value)} />
          </div>
          <nav className="vc-subnav" aria-label="Menu phân hệ">
            {filteredSubs.map((s, idx) => {
              const showGroup = idx === 0 || filteredSubs[idx - 1].group !== s.group
              return (
                <React.Fragment key={s.to}>
                  {showGroup && <div className="vc-nav-group">{s.group}</div>}
                  <NavLink to={s.to} end={s.end} onClick={() => setMobileNavOpen(false)} className={({ isActive }) => `vc-sublink ${isActive ? 'active' : ''}`}>
                    <Icon name={s.icon} size={15} />
                    <span>{s.label}</span>
                  </NavLink>
                </React.Fragment>
              )
            })}
          </nav>
          <div className="vc-sidebar-foot">
            <span>VinaCore Notify</span>
            <span className="badge primary">PRO</span>
          </div>
        </aside>

        <main className="vc-main">
          <div className="vc-subbar">
            <div className="breadcrumb">
              <span>{activeMod.label}</span>
              <span>/</span>
              <strong>{activeSub?.label}</strong>
            </div>
            <div className="row" style={{ gap: 8 }}>
              <select
                aria-label="Vai trò phiên làm việc"
                value={notifyRole}
                onChange={e => syncWorkspaceRole(e.target.value)}
                style={{ width: 'auto', padding: '4px 8px', fontSize: 12, fontWeight: 600 }}
              >
                <option value="Vận hành ZNS/SMS/Email">Vai trò: Vận hành ZNS/SMS/Email</option>
                <option value="Marketing">Vai trò: Marketing</option>
                <option value="Admin">Vai trò: Admin</option>
                <option value="Guest">Vai trò: Guest</option>
              </select>
              <button type="button" className="btn ghost sm" onClick={() => { setConsentMsg(''); setConsentOpen(true) }}>
                <Icon name="shield" size={14} /> NĐ 13/2023
              </button>
              <button type="button" className="btn ghost sm" onClick={() => api.exportNotificationsXlsx().catch(e => alert(e.message))}><Icon name="excel" size={14} /> Xuất Excel (.xlsx)</button>
              <button type="button" className="btn ghost sm" onClick={() => api.exportNotificationsPdf().catch(e => alert(e.message))}><Icon name="pdf" size={14} /> In / Tải PDF</button>
              <button type="button" className="btn ghost sm" onClick={() => nav('/dlq')}><Icon name="dlq" size={14} /> DLQ</button>
              <button type="button" className="btn sm" onClick={() => nav('/send')}><Icon name="send" size={14} /> Gửi thông báo</button>
            </div>
          </div>
          <div className="content-body"><Outlet /></div>
        </main>
      </div>

      {consentOpen && (
        <Modal
          title="Quyền riêng tư & Đồng thuận Dữ liệu (NĐ 13/2023)"
          onClose={() => setConsentOpen(false)}
          footer={
            <>
              <button type="button" className="btn gray sm" onClick={() => setConsentOpen(false)}>Đóng</button>
              <button
                type="button"
                className="btn sm"
                disabled={!consentVal.consentProfileAndLogin || !consentEmail.trim() || !consentName.trim()}
                onClick={async () => {
                  try {
                    const saved = await submitVinaConsent('', {
                      userId: consentEmail.trim(),
                      email: consentEmail.trim(),
                      fullName: consentName.trim(),
                      role: notifyRole,
                      systemCode: 'MiniNotify',
                      consentProfileAndLogin: consentVal.consentProfileAndLogin,
                      consentPreferencesAndAiHistory: consentVal.consentPreferencesAndAiHistory
                    })
                    setConsentMsg(`Đã lưu xác nhận đồng thuận NĐ 13/2023 (v${saved.policyVersion || '2026.1'}).`)
                  } catch (ex) {
                    setConsentMsg(ex?.message || 'Lỗi lưu đồng thuận.')
                  }
                }}
              >
                Lưu đồng thuận
              </button>
            </>
          }
        >
          <div style={{ display: 'grid', gap: 12 }}>
            <div className="form-grid">
              <div>
                <label>Họ và tên *</label>
                <input value={consentName} onChange={e => setConsentName(e.target.value)} required />
              </div>
              <div>
                <label>Email công việc *</label>
                <input type="email" value={consentEmail} onChange={e => setConsentEmail(e.target.value)} required />
              </div>
            </div>
            {consentMsg && <div className="flash ok" role="status"><span>{consentMsg}</span></div>}
            <VinaConsentCheckbox
              consentProfileAndLogin={consentVal.consentProfileAndLogin}
              consentPreferencesAndAiHistory={consentVal.consentPreferencesAndAiHistory}
              onChange={setConsentVal}
              showError={!consentVal.consentProfileAndLogin}
            />
          </div>
        </Modal>
      )}

      <VinaCopilotDrawer
        key={notifyRole}
        botName="NotifyCopilot"
        roleLabel={notifyRole}
        providerLabel="Gemini 3.5 Flash"
        welcomeMessage="Xin chào! Tôi là NotifyCopilot (Gemini 3.5 Flash AI v1.2.0) — trợ lý Vận hành ZNS/SMS/Email & Marketing của MiniNotify. Hãy hỏi trạng thái Provider SLA/Circuit Breaker, danh sách lỗi DLQ, báo cáo tiết kiệm ZNS hoặc gửi thử thông báo (có Thẻ Xác Nhận)."
        onActionConfirmed={() => window.dispatchEvent(new CustomEvent('mininotify-refresh'))}
        suggestedPrompts={[
          'Kiểm tra trạng thái Provider SLA và Circuit Breaker hiện tại',
          'Báo cáo BI chi phí và mức tiết kiệm nhờ ZNS',
          'Danh sách tin nhắn lỗi trong Dead-Letter Queue (DLQ)',
          'Gửi thử thông báo Zalo tới 0901234567 nội dung Kiểm tra vận hành ZNS'
        ]}
      />

      {cmdOpen && (
        <div className="modal-bg" onClick={() => setCmdOpen(false)}>
          <div className="modal cmd-modal" onClick={e => e.stopPropagation()}>
            <input autoFocus className="cmd-input" placeholder="Tìm nhật ký, DLQ, mẫu tin, định tuyến, BI..." value={cmdQ} onChange={e => setCmdQ(e.target.value)} />
            <div className="cmd-list">
              {cmdItems.map((it, i) => (
                <button key={i} type="button" className="cmd-item" onClick={() => { setCmdOpen(false); nav(it.to) }}>
                  <span>{it.label}</span>
                  <span className="pill">{it.cat}</span>
                </button>
              ))}
              {cmdItems.length === 0 && <div className="muted" style={{ padding: 14 }}>Không có kết quả phù hợp.</div>}
            </div>
          </div>
        </div>
      )}
    </div>
  )
}

export default function App() {
  const [orgState, setOrgState] = useState({ currentOrgId: '', items: [] })
  const reloadOrgs = () => api.orgs().then(r => setOrgState(r.data)).catch(() => {})
  useEffect(() => { reloadOrgs() }, [])

  return (
    <Routes>
      <Route path="/" element={<Layout orgState={orgState} />}>
        <Route index element={<Dashboard />} />
        <Route path="notifications" element={<Notifications />} />
        <Route path="campaigns" element={<CampaignsPage />} />
        <Route path="ab-tests" element={<AbTestsPage />} />
        <Route path="providers" element={<ProvidersPage />} />
        <Route path="webhooks" element={<WebhooksPage />} />
        <Route path="dlq" element={<DlqWorkbench />} />
        <Route path="templates" element={<Templates />} />
        <Route path="routing" element={<RoutingRules />} />
        <Route path="send" element={<Send />} />
        <Route path="reports" element={<BiReports />} />
        <Route path="masters/orgs" element={<Orgs onSwitched={reloadOrgs} />} />
      </Route>
    </Routes>
  )
}
