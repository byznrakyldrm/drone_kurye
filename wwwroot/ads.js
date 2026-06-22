// Google AdSense management — localStorage based
(function () {
  var DEFAULT_SLOTS = [
    { id: 'dashboard-sidebar',   label: 'Dashboard Sidebar (300×250)',  size: '300x250', page: 'dashboard' },
    { id: 'dashboard-leaderboard', label: 'Dashboard Bottom (728×90)', size: '728x90',  page: 'dashboard' },
    { id: 'map-sidebar',         label: 'Map Sidebar (300×250)',        size: '300x250', page: 'map'       },
    { id: 'history-banner',      label: 'History Table Bottom (728×90)', size: '728x90', page: 'history'  },
    { id: 'profile-bottom',      label: 'Profile Bottom (300×250)',      size: '300x250', page: 'profile'  },
    { id: 'drone3d-banner',      label: '3D View Bottom (728×90)',       size: '728x90',  page: 'drone3d'  },
  ];

  function getSlots() {
    try { return JSON.parse(localStorage.getItem('adSlots') || 'null') || DEFAULT_SLOTS; } catch { return DEFAULT_SLOTS; }
  }

  function saveSlots(slots) {
    localStorage.setItem('adSlots', JSON.stringify(slots));
  }

  window.initAds = function () {
    var slots = getSlots();
    document.querySelectorAll('.ad-container[data-ad-slot]').forEach(function (container) {
      var slotId = container.getAttribute('data-ad-slot');
      var slot = slots.find(function (s) { return s.id === slotId; });
      if (!slot) return;

      var enabled = slot.enabled !== false;
      container.style.display = enabled ? '' : 'none';

      if (enabled && slot.code && slot.code.trim()) {
        container.innerHTML = slot.code;
      }
    });
  };

  window.adAdmin = {
    getSlots: getSlots,
    saveSlots: saveSlots,
    DEFAULT_SLOTS: DEFAULT_SLOTS
  };
})();
