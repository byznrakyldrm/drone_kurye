(function () {
  // Toast animasyon CSS
  var style = document.createElement('style');
  style.textContent = `
    @keyframes notifSlideIn { from { opacity:0; transform:translateX(40px); } to { opacity:1; transform:translateX(0); } }
    @keyframes notifSlideOut { from { opacity:1; transform:translateX(0); } to { opacity:0; transform:translateX(40px); } }
  `;
  document.head.appendChild(style);

  var _unreadCount = 0;
  var _dropdownOpen = false;

  var ICONS = {
    LowBattery:       { e: '🔋', c: '#d29922' },
    ObstacleDetected: { e: '⚠️',  c: '#e8681a' },
    ConnectionLost:   { e: '📡', c: '#f85149' },
    Failsafe:         { e: '🚨', c: '#f85149' },
    ReturnToHome:     { e: '🏠', c: '#58a6ff' },
    General:          { e: 'ℹ️',  c: '#8b949e' }
  };

  function timeAgo(dateStr) {
    var diff = Math.floor((Date.now() - new Date(dateStr)) / 1000);
    if (diff < 60)    return diff + 's ago';
    if (diff < 3600)  return Math.floor(diff / 60) + 'm ago';
    if (diff < 86400) return Math.floor(diff / 3600) + 'h ago';
    return Math.floor(diff / 86400) + 'd ago';
  }

  function setBadge(n) {
    _unreadCount = Math.max(0, n);
    var badge = document.getElementById('notif-badge');
    if (!badge) return;
    badge.textContent = _unreadCount > 99 ? '99+' : _unreadCount;
    badge.style.display = _unreadCount > 0 ? 'flex' : 'none';
  }

  async function loadUnreadCount() {
    try {
      var res = await apiFetch('/api/notifications/unread-count');
      if (!res || !res.ok) return;
      var d = await res.json();
      setBadge(d.unreadCount || 0);
    } catch {}
  }

  async function loadNotifications() {
    var list = document.getElementById('notif-list');
    if (!list) return;
    list.innerHTML = '<div style="padding:20px;text-align:center;color:#8b949e;font-size:13px">Loading...</div>';
    try {
      var res = await apiFetch('/api/notifications');
      if (!res || !res.ok) { list.innerHTML = '<div style="padding:20px;text-align:center;color:#f85149;font-size:13px">Failed to load.</div>'; return; }
      var data = await res.json();
      var items = data.slice(0, 10);
      if (!items.length) {
        list.innerHTML = '<div style="padding:24px;text-align:center;color:#8b949e;font-size:13px">No notifications 🎉</div>';
        return;
      }
      list.innerHTML = items.map(function (n) {
        var ic = ICONS[n.type] || ICONS.General;
        return '<div style="display:flex;gap:10px;padding:10px 14px;border-bottom:1px solid #21262d;' + (n.isRead ? '' : 'background:#1c2128;') + '">'
          + '<span style="font-size:20px;line-height:1.4;flex-shrink:0">' + ic.e + '</span>'
          + '<div style="flex:1;min-width:0">'
          + '<div style="font-size:13px;color:#e6edf3;line-height:1.4">' + n.message + '</div>'
          + '<div style="font-size:11px;color:#8b949e;margin-top:3px">' + timeAgo(n.createdAt) + '</div>'
          + '</div>'
          + '</div>';
      }).join('');
    } catch { list.innerHTML = '<div style="padding:20px;text-align:center;color:#f85149;font-size:13px">Connection error.</div>'; }
  }

  function prependToList(n) {
    var list = document.getElementById('notif-list');
    if (!list || !_dropdownOpen) return;
    var ic = ICONS[n.type] || ICONS.General;
    // "Bildirim yok" mesajını kaldır
    if (list.querySelector('div[style*="Bildirim yok"]') || list.innerHTML.includes('Bildirim yok')) list.innerHTML = '';
    var el = document.createElement('div');
    el.style.cssText = 'display:flex;gap:10px;padding:10px 14px;border-bottom:1px solid #21262d;background:#1c2128;';
    el.innerHTML = '<span style="font-size:20px;line-height:1.4;flex-shrink:0">' + ic.e + '</span>'
      + '<div style="flex:1;min-width:0">'
      + '<div style="font-size:13px;color:#e6edf3;line-height:1.4">' + n.message + '</div>'
      + '<div style="font-size:11px;color:#8b949e;margin-top:3px">Just now</div>'
      + '</div>';
    list.insertBefore(el, list.firstChild);
  }

  async function markAllRead() {
    try {
      await apiFetch('/api/notifications/read-all', { method: 'PUT' });
      setBadge(0);
      var list = document.getElementById('notif-list');
      if (list) list.querySelectorAll('div[style*="background:#1c2128"]').forEach(function (el) { el.style.background = ''; });
    } catch {}
  }

  function showToast(type, message) {
    var ic = ICONS[type] || ICONS.General;
    // Mevcut toastların y pozisyonunu ayarla
    var existing = document.querySelectorAll('.notif-toast');
    var offset = 80 + existing.length * 76;
    var toast = document.createElement('div');
    toast.className = 'notif-toast';
    toast.style.cssText = 'position:fixed;bottom:' + offset + 'px;right:24px;z-index:99999;'
      + 'background:#161b22;border:1px solid #30363d;border-left:3px solid ' + ic.c + ';'
      + 'border-radius:10px;padding:12px 16px;max-width:320px;'
      + 'box-shadow:0 8px 32px #00000066;display:flex;gap:10px;align-items:flex-start;'
      + 'animation:notifSlideIn .3s ease;';
    toast.innerHTML = '<span style="font-size:20px;line-height:1.2;flex-shrink:0">' + ic.e + '</span>'
      + '<div><div style="font-size:13px;color:#e6edf3;font-weight:500;line-height:1.4">' + message + '</div>'
      + '<div style="font-size:11px;color:#8b949e;margin-top:2px">Just now</div></div>';
    document.body.appendChild(toast);
    setTimeout(function () {
      toast.style.animation = 'notifSlideOut .3s ease';
      setTimeout(function () { toast.remove(); }, 280);
    }, 3000);
  }

  function toggleDropdown() {
    var dd = document.getElementById('notif-dropdown');
    if (!dd) return;
    _dropdownOpen = !_dropdownOpen;
    dd.style.display = _dropdownOpen ? 'flex' : 'none';
    if (_dropdownOpen) loadNotifications();
  }

  // Dropdown dışına tıklayınca kapat
  document.addEventListener('click', function (e) {
    var btn = document.getElementById('notif-btn');
    var dd  = document.getElementById('notif-dropdown');
    if (!btn || !dd || !_dropdownOpen) return;
    if (!btn.contains(e.target) && !dd.contains(e.target)) {
      _dropdownOpen = false;
      dd.style.display = 'none';
    }
  });

  // ── Public API ──────────────────────────────────────────────────────────────

  // Sayfa yüklenince çağır
  window.initNotifications = function () {
    loadUnreadCount();
  };

  // SignalR bağlantısı olan sayfalar için
  window.initNotifSignalR = function (conn) {
    conn.on('ReceiveNotification', function (n) {
      setBadge(_unreadCount + 1);
      showToast(n.type, n.message);
      prependToList(n);
    });
  };

  window.notifToggle  = toggleDropdown;
  window.notifMarkAll = markAllRead;
})();
