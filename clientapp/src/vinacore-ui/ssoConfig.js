// Single source of truth for the MiniSSO base URL (override via VITE_SSO_AUTHORITY at build time).
const envAuthority = (typeof import.meta !== 'undefined' && import.meta.env && import.meta.env.VITE_SSO_AUTHORITY) || '';

export const SSO_ORIGIN = String(envAuthority || 'https://minisso-pw2f.onrender.com').replace(/\/+$/, '');
