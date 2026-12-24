import React from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import './vinacore-ui/styles/vinacore-responsive.css'
import App from './App.jsx'
import '@fontsource-variable/space-grotesk/wght.css'
import './styles.css'
import { VinaI18nProvider } from './vinacore-ui/index.js'

createRoot(document.getElementById('root')).render(
  <VinaI18nProvider>
    <BrowserRouter>
      <App />
    </BrowserRouter>
  </VinaI18nProvider>
)
