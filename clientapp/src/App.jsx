import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Routes, Route, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { api } from './api'
import { Icon, Modal } from './components/Ui'
import { VinaAppSwitcherButton, VinaNotifBell, VinaRowDetailHost, VinaCopilotDrawer, VinaPageExportProvider, useVinaPageExportContext, VinaLanguageSwitcher } from './vinacore-ui/index.js'
import { Dashboard, BiReports } from './pages/DashboardAndBi'
import { Notifications, DlqWorkbench } from './pages/NotificationsAndDlq'
import { Templates, RoutingRules } from './pages/TemplatesAndRouting'
import { Send, Orgs } from './pages/SendAndOrgs'
import { CampaignsPage, AbTestsPage } from './pages/CampaignsAndAbPage'
import { AudienceDetailPage, CampaignDetailPage, TemplateDetailPage } from './pages/NotifyDetailPages'
import { ProvidersPage, WebhooksPage } from './pages/ProvidersAndWebhooksPage'

const MODULES = [
  {
    key: 'overview', label: 'Tổng quan & Báo cáo', icon: 'dash', path: '/',
    match: (p) => p === '/' || p.startsWith('/reports'),
    subs: [
      { to: '/', label: 'Tổng quan gửi tin', icon: 'dash', end: true, group: 'Báo cáo & Tổng quan' },
      { to: '/reports', label: 'Báo cáo giao tin, cam kết & chi phí', icon: 'bar', group: 'Báo cáo & Tổng quan' }
    ]
  },
  {
    key: 'catalog', label: 'Nhà cung cấp & Mẫu tin', icon: 'tpl', path: '/providers',
    match: (p) => p.startsWith('/providers') || p.startsWith('/templates') || p.startsWith('/masters'),
    subs: [
      { to: '/providers', label: 'Nhà cung cấp Zalo/SMS/Email', icon: 'shield', group: 'Nhà cung cấp & Mẫu tin' },
      { to: '/templates', label: 'Soạn mẫu tin & Bảng giá', icon: 'tpl', group: 'Nhà cung cấp & Mẫu tin' },
      { to: '/masters/orgs', label: 'Quản lý tổ chức & Khóa API', icon: 'org', group: 'Nhà cung cấp & Mẫu tin' }
    ]
  },
  {
    key: 'ops', label: 'Duyệt & Gửi tin', icon: 'send', path: '/campaigns',
    match: (p) => p.startsWith('/ab-tests') || p.startsWith('/campaigns') || p.startsWith('/audiences') || p.startsWith('/send') || p.startsWith('/notifications'),
    subs: [
      { to: '/ab-tests', label: 'Duyệt mẫu & Thử nghiệm A/B', icon: 'flask', group: 'Duyệt, Chiến dịch & Gửi tin' },
      { to: '/campaigns', label: 'Chiến dịch & Nhóm khách nhận', icon: 'clock', group: 'Duyệt, Chiến dịch & Gửi tin' },
      { to: '/send', label: 'Gửi tin (đơn lẻ & hàng loạt)', icon: 'send', group: 'Duyệt, Chiến dịch & Gửi tin' },
      { to: '/notifications', label: 'Nhật ký tin đã gửi', icon: 'list', group: 'Duyệt, Chiến dịch & Gửi tin' }
    ]
  },
  {
    key: 'control', label: 'Định tuyến & Tin lỗi', icon: 'dlq', path: '/dlq',
    match: (p) => p.startsWith('/routing') || p.startsWith('/dlq') || p.startsWith('/webhooks'),
    subs: [
      { to: '/routing', label: 'Tự động đổi kênh khi gửi lỗi', icon: 'route', group: 'Định tuyến & Xử lý tin lỗi' },
      { to: '/dlq', label: 'Tin gửi lỗi & Đối soát', icon: 'dlq', group: 'Định tuyến & Xử lý tin lỗi' },
      { to: '/webhooks', label: 'Webhook & Gửi lại sự kiện', icon: 'hook', group: 'Định tuyến & Xử lý tin lỗi' }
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
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false)
  const [ssoError, setSsoError] = useState(() => new URLSearchParams(window.location.search).get('sso_error') || '')
  const [openGroups, setOpenGroups] = useState({})
  const [mobileNavOpen, setMobileNavOpen] = useState(false)
  const [subFilter, setSubFilter] = useState('')
  const [cmdOpen, setCmdOpen] = useState(false)
  const [cmdQ, setCmdQ] = useState('')
  const [notifyRole, setNotifyRole] = useState('Vận hành ZNS/SMS/Email')
  const [session, setSession] = useState({
    authenticated: false,
    checked: false,
    name: null,
    email: null,
    tenant: null,
    roles: [],
    ssoAuthority: 'https://minisso-pw2f.onrender.com',
    ssoLoginUrl: '/api/auth/sso/login',
    ssoRegisterUrl: 'https://minisso-pw2f.onrender.com/register',
    ssoPortalUrl: 'https://minisso-pw2f.onrender.com/portal'
  })
  const [sessionModalOpen, setSessionModalOpen] = useState(false)
  const [flashMsg, setFlashMsg] = useState(null)
  const [exportBusy, setExportBusy] = useState('')
  const cmdDownOnBackdrop = useRef(false)
  const { exportConfig } = useVinaPageExportContext()

  const flash = useCallback((ok, text) => {
    setFlashMsg({ ok, text })
    setTimeout(() => {
      setFlashMsg(cur => (cur?.text === text ? null : cur))
    }, 5500)
  }, [])

  const startSsoLogin = useCallback(() => {
    const returnTo = `${window.location.pathname}${window.location.search}${window.location.hash}`
    const base = session?.ssoLoginUrl || '/api/auth/sso/login'
    window.location.assign(`${base}?returnTo=${encodeURIComponent(returnTo)}`)
  }, [session?.ssoLoginUrl])

  const fetchSession = useCallback(async () => {
    try {
      const r = await fetch('/api/auth/session', { credentials: 'same-origin' })
      if (r.ok) {
        const data = await r.json()
        setSession(prev => ({ ...prev, ...data, checked: true }))
        return data
      }
    } catch {}
    setSession(prev => ({ ...prev, authenticated: false, checked: true }))
    return null
  }, [])

  const handleLogout = async () => {
    let ssoLogoutUrl = null
    try {
      const res = await fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin' })
      const data = await res.json().catch(() => ({}))
      ssoLogoutUrl = data?.ssoLogoutUrl || null
    } catch {}
    setSession(prev => ({ ...prev, authenticated: false, checked: true, name: null, email: null, tenant: null, roles: [] }))
    if (ssoLogoutUrl) {
      window.location.assign(ssoLogoutUrl)
    }
  }

  const syncWorkspaceRole = async (nextRole) => {
    setNotifyRole(nextRole)
    await fetch('/api/v1/auth/workspace-session', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      credentials: 'same-origin',
      body: JSON.stringify({ role: nextRole, fullName: `Chuyên viên ${nextRole}`, email: 'ops@mininotify.vn' })
    }).catch(() => {})
  }

  useEffect(() => {
    syncWorkspaceRole(notifyRole)
    fetchSession()
  }, [])

  useEffect(() => {
    const params = new URLSearchParams(window.location.search)
    if (params.get('sso_error')) {
      setSsoError(params.get('sso_error'))
      params.delete('sso_error')
      const clean = `${window.location.pathname}${params.toString() ? `?${params}` : ''}${window.location.hash}`
      window.history.replaceState({}, '', clean)
    }
  }, [])

  useEffect(() => { setMobileNavOpen(false) }, [loc.pathname])

  const activeMod = useMemo(() => MODULES.find(m => m.match(loc.pathname)) || MODULES[0], [loc.pathname])
  const activeSub = useMemo(() => ALL_SUBS.find(s => loc.pathname === s.to || (s.to !== '/' && loc.pathname.startsWith(s.to))) || activeMod.subs[0], [activeMod, loc.pathname])

  const ssoRetrying = Boolean(
    ssoError &&
      (() => {
        try {
          return sessionStorage.getItem('vc_sso_retried') !== '1'
        } catch {
          return false
        }
      })()
  )

  useEffect(() => {
    if (session.authenticated) {
      try { sessionStorage.removeItem('vc_sso_retried') } catch {}
      return
    }
    if (!session.checked) return
    if (!ssoError) {
      startSsoLogin()
      return
    }
    try {
      if (sessionStorage.getItem('vc_sso_retried') !== '1') {
        const t = setTimeout(() => {
          try { sessionStorage.setItem('vc_sso_retried', '1') } catch {}
          startSsoLogin()
        }, 1200)
        return () => clearTimeout(t)
      }
    } catch {}
  }, [session.checked, session.authenticated, ssoError, startSsoLogin])

  useEffect(() => {
    const h = (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault(); setCmdOpen(o => !o); setCmdQ('')
      } else if (e.key === 'Escape') {
        setCmdOpen(false)
        setSessionModalOpen(false)
        setMobileNavOpen(false)
      }
    }
    window.addEventListener('keydown', h)
    return () => window.removeEventListener('keydown', h)
  }, [])

  const cmdItems = useMemo(() => {
    const all = [
      { label: 'Bảng điều khiển gửi thông báo', cat: 'Tổng quan', to: '/' },
      { label: 'Báo cáo tỉ lệ giao tin & chi phí', cat: 'Báo cáo', to: '/reports' },
      { label: 'Chiến dịch & Nhóm khách nhận', cat: 'Chiến dịch', to: '/campaigns' },
      { label: 'Thử nghiệm A/B mẫu tin', cat: 'Tối ưu hóa', to: '/ab-tests' },
      { label: 'Tình trạng nhà cung cấp', cat: 'Hạ tầng', to: '/providers' },
      { label: 'Webhook & Gửi lại sự kiện', cat: 'Tích hợp', to: '/webhooks' },
      { label: 'Nhật ký thông báo & lần gửi lại', cat: 'Vận hành', to: '/notifications' },
      { label: 'Tin gửi lỗi cần xử lý', cat: 'Vận hành', to: '/dlq' },
      { label: 'Gửi thông minh (Zalo → SMS → Email)', cat: 'Vận hành', to: '/send' },
      { label: 'Gửi hàng loạt', cat: 'Vận hành', to: '/send?mode=batch' },
      { label: 'Mẫu thông báo & Thử biến', cat: 'Master Data', to: '/templates' },
      { label: 'Luật định tuyến & Tự đổi kênh', cat: 'Master Data', to: '/routing' },
      { label: 'Quản lý tổ chức & Khóa API', cat: 'Master Data', to: '/masters/orgs' }
    ]
    const q = cmdQ.trim().toLowerCase()
    return q ? all.filter(x => x.label.toLowerCase().includes(q) || x.cat.toLowerCase().includes(q)) : all
  }, [cmdQ])

  const filterQ = subFilter.trim().toLowerCase()
  const filteredSubs = SIDEBAR_TIERS.filter(s => !filterQ || `${s.label} ${s.group}`.toLowerCase().includes(filterQ))
  const navGroups = filteredSubs.reduce((acc, s) => {
    const last = acc[acc.length - 1]
    if (last && last.group === s.group) last.items.push(s)
    else acc.push({ group: s.group, items: [s] })
    return acc
  }, [])
  const toggleGroup = (g) => setOpenGroups(prev => ({ ...prev, [g]: !prev[g] }))

  const EXPORT_ROUTES = ['/notifications', '/dlq', '/reports', '/campaigns', '/audiences', '/templates', '/routing', '/masters/orgs']
  const exportAllowed = EXPORT_ROUTES.some(r => loc.pathname === r || loc.pathname.startsWith(`${r}/`))
  const canExcel = exportAllowed && !!exportConfig?.onExportExcel
  const canPdf = exportAllowed && !!exportConfig?.onExportPdf

  const handleOrgSwitch = async (id) => {
    await api.switchOrg(id)
    window.location.reload()
  }

  const handleScreenExport = async (kind) => {
    if (exportBusy) return
    const handler = kind === 'xlsx' ? exportConfig?.onExportExcel : exportConfig?.onExportPdf
    if (!handler) {
      flash(false, `Màn hình "${activeSub?.label || 'hiện tại'}" chưa sẵn sàng dữ liệu để xuất ${kind.toUpperCase()}.`)
      return
    }
    setExportBusy(kind)
    try {
      await handler()
      flash(true, `Đã xuất ${kind === 'xlsx' ? 'Excel (.xlsx)' : 'PDF (.pdf)'} cho màn hình: ${exportConfig?.title || activeSub?.label}.`)
    } catch (e) {
      flash(false, e?.message || 'Xuất tệp thất bại.')
    } finally {
      setExportBusy('')
    }
  }

  const ssoAuthority = session?.ssoAuthority || 'https://minisso-pw2f.onrender.com'
  const ssoPortalUrl = session?.ssoPortalUrl || `${ssoAuthority}/portal`
  const copilotRoleLabel = (session?.authenticated && session?.roles?.length) ? session.roles.join(', ') : notifyRole

  if (!session.checked || (!session.authenticated && (!ssoError || ssoRetrying))) {
    return (
      <div style={{ minHeight: '100dvh', display: 'grid', placeItems: 'center', background: '#0f172a', color: '#e2e8f0', padding: 24, textAlign: 'center' }}>
        <div>Đang đồng bộ phiên đăng nhập tập trung MiniSSO...</div>
      </div>
    )
  }

  if (!session.authenticated) {
    return (
      <div style={{ minHeight: '100dvh', display: 'grid', placeItems: 'center', background: '#0f172a', padding: 24 }}>
        <div className="card" style={{ maxWidth: 420, width: '100%', textAlign: 'center', marginBottom: 0 }}>
          <h2 className="card-title" style={{ marginBottom: 8 }}>MiniNotify</h2>
          <p className="muted">Đăng nhập tập trung MiniSSO chưa hoàn tất ({ssoError}). Vui lòng thử lại.</p>
          <div style={{ display: 'grid', gap: 10, marginTop: 14 }}>
            <button type="button" className="btn" onClick={startSsoLogin}>Đăng nhập qua MiniSSO</button>
          </div>
        </div>
      </div>
    )
  }

  return (
    <div className={`vc-shell ${sidebarCollapsed ? 'sidebar-collapsed' : ''}`}>
      <VinaRowDetailHost />
      <header className="vc-topbar">
        <div className="vc-topbar-left">
          <button type="button" className="mobile-menu-btn" aria-label="Mở menu" aria-expanded={mobileNavOpen} onClick={() => setMobileNavOpen(o => !o)}>
            <Icon name="menu" size={20} />
          </button>
          <button
            type="button"
            className="vc-tb-btn vc-tb-icon vc-sidebar-toggle"
            title={sidebarCollapsed ? 'Mở rộng menu trái' : 'Thu gọn menu trái'}
            aria-label={sidebarCollapsed ? 'Mở rộng menu trái' : 'Thu gọn menu trái'}
            aria-pressed={sidebarCollapsed}
            onClick={() => setSidebarCollapsed(c => !c)}
          >
            <Icon name={sidebarCollapsed ? 'panelLeftOpen' : 'panelLeftClose'} size={17} />
          </button>
          <VinaAppSwitcherButton />
          <div className="vc-brand" onClick={() => nav('/')}>
            <div className="vc-brand-mark"><Icon name="brand" size={18} /></div>
            <div>
              <div className="vc-brand-name">MiniNotify</div>
              <div className="vc-brand-sub">Omnichannel Hub</div>
            </div>
          </div>

          <div className="vc-top-context">
            <span className="vc-top-context-group">{activeMod.label}</span>
            <span className="vc-top-context-sep" aria-hidden="true">/</span>
            <strong>{activeSub?.label}</strong>
          </div>
        </div>

        <div className="vc-top-right">
          <VinaNotifBell />
          <VinaLanguageSwitcher />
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
          <button type="button" className="vc-top-btn" onClick={() => { setCmdOpen(true); setCmdQ('') }}>
            <Icon name="search" size={13} /> <span className="vc-kbd">Ctrl+K</span>
          </button>
          <button type="button" className="vc-top-btn" onClick={() => setSessionModalOpen(true)}>
            {session.tenant ? `[${session.tenant}] ` : ''}{session.name || session.email || 'Tài khoản'}
          </button>
          <button type="button" className="vc-top-btn" onClick={handleLogout}>
            <Icon name="logout" size={14} /> <span>Đăng xuất</span>
          </button>
        </div>
      </header>

      <div className="vc-body">
        {mobileNavOpen && <div className="mobile-nav-backdrop" onClick={() => setMobileNavOpen(false)} />}
        <aside className={`vc-sidebar ${sidebarCollapsed ? 'collapsed' : ''} ${mobileNavOpen ? 'mobile-open' : ''}`}>
          <div className="vc-sidebar-head">
            <span className="vc-sidebar-title">Danh mục &amp; Nghiệp vụ</span>
            <button type="button" className="vc-collapse-btn" onClick={() => setSidebarCollapsed(c => !c)} aria-label="Thu gọn menu">
              <Icon name={sidebarCollapsed ? 'panelLeftOpen' : 'panelLeftClose'} size={15} />
            </button>
            <button type="button" className="vc-sidebar-close" aria-label="Đóng menu" onClick={() => setMobileNavOpen(false)}>
              <Icon name="close" size={15} />
            </button>
          </div>
          <div className="vc-sidebar-search">
            <input placeholder="Lọc chức năng..." value={subFilter} onChange={e => setSubFilter(e.target.value)} />
          </div>
          <nav className="vc-subnav" aria-label="Menu phân hệ">
            {navGroups.map(g => {
              const isOpen = !!filterQ || !!openGroups[g.group]
              return (
                <div key={g.group} className="vc-nav-section">
                  <button type="button" className="vc-nav-group vc-nav-group-btn" aria-expanded={isOpen} onClick={() => toggleGroup(g.group)}>
                    <span className="vc-nav-group-label">{g.group}</span>
                    <span className="vc-nav-group-chev" aria-hidden="true">
                      <Icon name={isOpen ? 'chevronDown' : 'chevronRight'} size={15} />
                    </span>
                  </button>
                  {isOpen && g.items.map(s => (
                    <NavLink key={s.to} to={s.to} end={s.end} onClick={() => setMobileNavOpen(false)} className={({ isActive }) => `vc-sublink ${isActive ? 'active' : ''}`}>
                      <Icon name={s.icon} size={15} />
                      <span>{s.label}</span>
                    </NavLink>
                  ))}
                </div>
              )
            })}
          </nav>
          <div className="vc-sidebar-foot">
            <a href={ssoPortalUrl} target="_blank" rel="noreferrer" style={{ color: 'var(--brand)', fontWeight: 600, textDecoration: 'none' }}>
              ← Cổng 39 App
            </a>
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
              {canExcel && (
                <button type="button" className="btn ghost sm" disabled={!!exportBusy} onClick={() => handleScreenExport('xlsx')} title={`Xuất Excel (.xlsx) · ${exportConfig?.title || activeSub?.label || ''}`}>
                  <Icon name="excel" size={14} /> {exportBusy === 'xlsx' ? 'Đang xuất...' : 'Xuất Excel (.xlsx)'}
                </button>
              )}
              {canPdf && (
                <button type="button" className="btn ghost sm" disabled={!!exportBusy} onClick={() => handleScreenExport('pdf')} title={`In / Tải PDF · ${exportConfig?.title || activeSub?.label || ''}`}>
                  <Icon name="pdf" size={14} /> {exportBusy === 'pdf' ? 'Đang tạo...' : 'In / Tải PDF'}
                </button>
              )}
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
              <button type="button" className="btn ghost sm" onClick={() => nav('/dlq')}><Icon name="dlq" size={14} /> Tin lỗi</button>
              <button type="button" className="btn sm" onClick={() => nav('/send')}><Icon name="send" size={14} /> Gửi thông báo</button>
            </div>
          </div>
          <div className="content-body">
            {flashMsg && (
              <div className={`flash ${flashMsg.ok ? 'ok' : 'err'}`}>
                <span>{flashMsg.text}</span>
                <button type="button" className="btn xs gray" onClick={() => setFlashMsg(null)}>Đóng</button>
              </div>
            )}
            <Outlet context={{ flash }} />
          </div>
        </main>
      </div>

      {sessionModalOpen && (
        <Modal
          title="Tài khoản & Tổ chức (MiniSSO Tập trung)"
          small
          onClose={() => setSessionModalOpen(false)}
          footer={
            <>
              <button
                type="button"
                className="btn danger sm"
                onClick={() => {
                  setSessionModalOpen(false)
                  handleLogout()
                }}
              >
                Đăng xuất SSO
              </button>
              <a
                href={`${ssoAuthority}/privacy-consent`}
                target="_blank"
                rel="noreferrer"
                className="btn ghost sm"
                style={{ textDecoration: 'none' }}
              >
                Quản trị tài khoản &amp; NĐ 13
              </a>
              <button type="button" className="btn sm" onClick={() => setSessionModalOpen(false)}>Đóng</button>
            </>
          }
        >
          <div className="dl" style={{ marginBottom: 0 }}>
            <div className="dl-item"><span className="k">Tổ chức</span><span className="v"><b>{session?.tenant || 'Chưa chọn tổ chức'}</b></span></div>
            <div className="dl-item"><span className="k">Người dùng</span><span className="v">{session?.name || '—'}</span></div>
            <div className="dl-item"><span className="k">Email</span><span className="v">{session?.email || '—'}</span></div>
            <div className="dl-item"><span className="k">Vai trò</span><span className="v mono">{(session?.roles || []).join(', ') || 'User'}</span></div>
          </div>
        </Modal>
      )}

      <VinaCopilotDrawer
        key={session?.email || notifyRole}
        botName="NotifyCopilot"
        ssoLoginUrl="/api/auth/sso/login"
        roleLabel={copilotRoleLabel}
        providerLabel="Gemini 3.5 Flash"
        welcomeMessage="Xin chào! Tôi là NotifyCopilot (Gemini 3.5 Flash AI v1.2.0) — trợ lý Vận hành ZNS/SMS/Email & Marketing của MiniNotify. Hãy hỏi trạng thái nhà cung cấp & cơ chế ngắt kết nối tự động, danh sách lỗi DLQ, báo cáo tiết kiệm ZNS hoặc gửi thử thông báo (có Thẻ Xác Nhận)."
        onActionConfirmed={() => window.dispatchEvent(new CustomEvent('mininotify-refresh'))}
        suggestedPrompts={[
          'Kiểm tra trạng thái nhà cung cấp và ngắt kết nối tự động hiện tại',
          'Báo cáo BI chi phí và mức tiết kiệm nhờ ZNS',
          'Danh sách tin nhắn lỗi trong Dead-Letter Queue (DLQ)',
          'Gửi thử thông báo Zalo tới 0901234567 nội dung Kiểm tra vận hành ZNS'
        ]}
      />

      {cmdOpen && (
        <div
          className="modal-bg"
          onMouseDown={e => { cmdDownOnBackdrop.current = e.target === e.currentTarget }}
          onClick={e => {
            if (cmdDownOnBackdrop.current && e.target === e.currentTarget) setCmdOpen(false)
            cmdDownOnBackdrop.current = false
          }}
        >
          <div className="modal cmd-modal">
            <input autoFocus className="cmd-input" placeholder="Tìm nhật ký, tin lỗi, mẫu tin, định tuyến, báo cáo..." value={cmdQ} onChange={e => setCmdQ(e.target.value)} />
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
    <VinaPageExportProvider>
      <Routes>
        <Route path="/" element={<Layout orgState={orgState} />}>
          <Route index element={<Dashboard />} />
          <Route path="notifications" element={<Notifications />} />
          <Route path="campaigns" element={<CampaignsPage />} />
          <Route path="campaigns/:id" element={<CampaignDetailPage />} />
          <Route path="audiences/:id" element={<AudienceDetailPage />} />
          <Route path="ab-tests" element={<AbTestsPage />} />
          <Route path="providers" element={<ProvidersPage />} />
          <Route path="webhooks" element={<WebhooksPage />} />
          <Route path="dlq" element={<DlqWorkbench />} />
          <Route path="templates" element={<Templates />} />
          <Route path="templates/new" element={<TemplateDetailPage />} />
          <Route path="templates/:id" element={<TemplateDetailPage />} />
          <Route path="routing" element={<RoutingRules />} />
          <Route path="send" element={<Send />} />
          <Route path="reports" element={<BiReports />} />
          <Route path="masters/orgs" element={<Orgs onSwitched={reloadOrgs} />} />
        </Route>
      </Routes>
    </VinaPageExportProvider>
  )
}
