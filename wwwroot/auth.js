// ── Sabitler ────────────────────────────────────────────────────────────────
const BASE = (location.hostname === "localhost" && (location.port === "53374" || location.port === "53375"))
  ? "https://localhost:53374"
  : "";

// ── Token yönetimi ───────────────────────────────────────────────────────────
function getToken()   { return localStorage.getItem("accessToken"); }
function getUser()    { return JSON.parse(localStorage.getItem("user") || "{}"); }
function isLoggedIn() { return !!getToken(); }

function requireAuth() {
  if (!isLoggedIn()) { window.location.href = "/login.html"; return false; }
  return true;
}

function requireAdmin() {
  if (!requireAuth()) return false;
  if (getUser().role !== "Admin") { window.location.href = "/dashboard.html"; return false; }
  return true;
}

// ── API çağrısı (token otomatik eklenir) ────────────────────────────────────
async function apiFetch(path, options = {}) {
  options.headers = options.headers || {};
  options.headers["Content-Type"] = "application/json";
  options.headers["Authorization"] = "Bearer " + getToken();

  var res = await fetch(BASE + path, options);

  // Token süresi dolmuşsa refresh dene
  if (res.status === 401) {
    var refreshed = await tryRefresh();
    if (refreshed) {
      options.headers["Authorization"] = "Bearer " + getToken();
      res = await fetch(BASE + path, options);
    } else {
      logout();
      return null;
    }
  }
  return res;
}

async function tryRefresh() {
  var rt = localStorage.getItem("refreshToken");
  if (!rt) return false;
  try {
    var res = await fetch(BASE + "/api/Auth/refresh", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ refreshToken: rt })
    });
    if (!res.ok) return false;
    var data = await res.json();
    localStorage.setItem("accessToken", data.accessToken);
    localStorage.setItem("refreshToken", data.refreshToken);
    localStorage.setItem("user", JSON.stringify(data.user));
    return true;
  } catch { return false; }
}

async function logout() {
  var rt = localStorage.getItem("refreshToken");
  if (rt) {
    try {
      await fetch(BASE + "/api/Auth/logout", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ refreshToken: rt })
      });
    } catch {}
  }
  localStorage.clear();
  window.location.href = "/login.html";
}

// ── Navbar render ────────────────────────────────────────────────────────────
function renderNavbar(activePage) {
  var user = getUser();
  var isAdmin = user.role === "Admin";

  var navItems = [
    { href: "/dashboard.html",   label: "Dashboard",    id: "dashboard"    },
    { href: "/map.html",         label: "Live Map",     id: "map"          },
    { href: "/drone3d.html",     label: "3D View",      id: "drone3d"      },
    { href: "/history.html",     label: "History",      id: "history"      },
    { href: "/subscription.html",label: "Upgrade",      id: "subscription" },
    { href: "/profile.html",     label: "Profile",      id: "profile"      },
  ];
  if (isAdmin) {
    navItems.push({ href: "/admin.html", label: "Admin Panel", id: "admin" });
  }

  var roleBg = { Guest: "#21262d", Subscriber: "#1a3a2a", Admin: "#2d1a3a" };
  var roleColor = { Guest: "#8b949e", Subscriber: "#3fb950", Admin: "#a371f7" };
  var role = user.role || "Guest";

  var navHtml = `
  <nav style="background:#161b22;border-bottom:1px solid #30363d;padding:0 20px;display:flex;align-items:center;justify-content:space-between;height:56px;position:sticky;top:0;z-index:100;">
    <div style="display:flex;align-items:center;gap:24px;">
      <span style="font-size:16px;font-weight:700;color:#58a6ff;">Drone Kurye</span>
      <div style="display:flex;gap:4px;">
        ${navItems.map(item => `
          <a href="${item.href}" style="padding:6px 14px;border-radius:6px;font-size:13px;text-decoration:none;
            background:${activePage===item.id?"#21262d":"transparent"};
            color:${activePage===item.id?"#e6edf3":"#8b949e"};
            border:1px solid ${activePage===item.id?"#30363d":"transparent"};">
            ${item.label}
          </a>
        `).join("")}
      </div>
    </div>
    <div style="display:flex;align-items:center;gap:10px;">
      <span style="font-size:13px;color:#e6edf3;">${user.fullName || user.email || ""}</span>
      <span style="font-size:11px;padding:2px 8px;border-radius:20px;background:${roleBg[role]||"#21262d"};color:${roleColor[role]||"#8b949e"};">${role}</span>
      <div style="position:relative;" id="notif-btn" onclick="notifToggle()">
        <button style="background:transparent;border:1px solid #30363d;border-radius:6px;padding:5px 10px;color:#8b949e;font-size:15px;cursor:pointer;line-height:1;">🔔</button>
        <span id="notif-badge" style="position:absolute;top:-6px;right:-6px;background:#f85149;color:#fff;border-radius:10px;min-width:18px;height:18px;font-size:10px;font-weight:700;display:none;align-items:center;justify-content:center;padding:0 4px;pointer-events:none;">0</span>
        <div id="notif-dropdown" style="display:none;position:absolute;top:calc(100% + 8px);right:0;width:340px;background:#161b22;border:1px solid #30363d;border-radius:10px;box-shadow:0 8px 32px #00000088;flex-direction:column;z-index:9999;max-height:420px;overflow:hidden;">
          <div style="padding:10px 14px;border-bottom:1px solid #30363d;display:flex;justify-content:space-between;align-items:center;flex-shrink:0;">
            <span style="font-size:13px;font-weight:600;color:#e6edf3;">Notifications</span>
            <button onclick="event.stopPropagation();notifMarkAll();" style="background:transparent;border:none;color:#58a6ff;font-size:12px;cursor:pointer;padding:2px 4px;">Mark all as read</button>
          </div>
          <div id="notif-list" style="overflow-y:auto;max-height:360px;"></div>
        </div>
      </div>
      <button onclick="logout()" style="background:transparent;border:1px solid #30363d;border-radius:6px;padding:5px 12px;color:#f85149;font-size:12px;cursor:pointer;">Log Out</button>
    </div>
  </nav>`;

  document.getElementById("navbar-container").innerHTML = navHtml;
}
