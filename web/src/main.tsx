import { createRoot } from 'react-dom/client'
import { BrowserRouter, Route, Routes } from 'react-router-dom'
import Home from './pages/Home'
import Setup from './pages/Setup'
import Party from './pages/Party'
import SummaryPage from './pages/Summary'
import './styles.css'

// Bez StrictMode – podwójne efekty psułyby odtwarzacz YouTube.
createRoot(document.getElementById('root')!).render(
  <BrowserRouter>
    <Routes>
      <Route path="/" element={<Home />} />
      <Route path="/setup" element={<Setup />} />
      <Route path="/p/:code" element={<Party />} />
      <Route path="/p/:code/summary" element={<SummaryPage />} />
      <Route path="*" element={<Home />} />
    </Routes>
  </BrowserRouter>
)
