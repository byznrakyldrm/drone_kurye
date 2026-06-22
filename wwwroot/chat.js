// ── Drone Kurye Chat Widget ────────────────────────────────────────────────
(function() {
  var history = [];
  var isOpen = false;
  var isLoading = false;

  var css = `
    #dk-chat-btn {
      position: fixed; bottom: 24px; right: 24px; z-index: 9999;
      width: 54px; height: 54px; border-radius: 50%;
      background: #238636; border: none; cursor: pointer;
      box-shadow: 0 4px 20px #00000055;
      font-size: 24px; display: flex; align-items: center; justify-content: center;
      transition: transform 0.2s, background 0.2s;
    }
    #dk-chat-btn:hover { background: #2ea043; transform: scale(1.08); }
    #dk-chat-badge {
      position: absolute; top: -4px; right: -4px;
      background: #f85149; color: #fff; border-radius: 50%;
      width: 18px; height: 18px; font-size: 11px; font-weight: 700;
      display: flex; align-items: center; justify-content: center;
      display: none;
    }
    #dk-chat-window {
      position: fixed; bottom: 90px; right: 24px; z-index: 9998;
      width: 360px; max-height: 520px;
      background: #161b22; border: 1px solid #30363d; border-radius: 14px;
      display: none; flex-direction: column;
      box-shadow: 0 8px 40px #00000066;
      font-family: 'Segoe UI', sans-serif;
    }
    #dk-chat-window.open { display: flex; }
    .dk-chat-header {
      padding: 14px 16px; border-bottom: 1px solid #21262d;
      display: flex; align-items: center; justify-content: space-between;
    }
    .dk-chat-title { font-size: 14px; font-weight: 600; color: #e6edf3; }
    .dk-chat-subtitle { font-size: 11px; color: #8b949e; margin-top: 2px; }
    .dk-chat-close { background: none; border: none; color: #8b949e; cursor: pointer; font-size: 18px; padding: 0; line-height: 1; }
    .dk-chat-close:hover { color: #e6edf3; }
    .dk-chat-messages {
      flex: 1; overflow-y: auto; padding: 14px;
      display: flex; flex-direction: column; gap: 10px;
      max-height: 360px;
    }
    .dk-msg { max-width: 85%; padding: 9px 13px; border-radius: 12px; font-size: 13px; line-height: 1.5; }
    .dk-msg-user { background: #238636; color: #fff; align-self: flex-end; border-bottom-right-radius: 4px; }
    .dk-msg-bot  { background: #21262d; color: #e6edf3; align-self: flex-start; border-bottom-left-radius: 4px; }
    .dk-msg-system { background: #1a2a3a; color: #58a6ff; align-self: center; font-size: 11px; text-align: center; border-radius: 8px; padding: 6px 12px; }
    .dk-typing { display: flex; gap: 4px; padding: 10px 14px; }
    .dk-typing span { width: 7px; height: 7px; background: #8b949e; border-radius: 50%; animation: dk-bounce 1.2s infinite; }
    .dk-typing span:nth-child(2) { animation-delay: 0.2s; }
    .dk-typing span:nth-child(3) { animation-delay: 0.4s; }
    @keyframes dk-bounce { 0%,80%,100%{transform:translateY(0)} 40%{transform:translateY(-8px)} }
    .dk-chat-input-row {
      padding: 12px; border-top: 1px solid #21262d;
      display: flex; gap: 8px; align-items: flex-end;
    }
    .dk-chat-input {
      flex: 1; background: #0d1117; border: 1px solid #30363d;
      border-radius: 8px; color: #e6edf3; padding: 9px 12px;
      font-size: 13px; resize: none; max-height: 100px; outline: none;
      font-family: inherit; line-height: 1.4;
    }
    .dk-chat-input:focus { border-color: #238636; }
    .dk-chat-send {
      background: #238636; border: none; border-radius: 8px;
      width: 36px; height: 36px; color: #fff; cursor: pointer;
      font-size: 16px; display: flex; align-items: center; justify-content: center;
      flex-shrink: 0; transition: background 0.2s;
    }
    .dk-chat-send:hover { background: #2ea043; }
    .dk-chat-send:disabled { background: #21262d; cursor: not-allowed; }
    .dk-limit-bar {
      padding: 6px 14px; font-size: 11px; color: #8b949e;
      border-top: 1px solid #21262d; text-align: center;
    }
    .dk-limit-bar a { color: #58a6ff; text-decoration: none; }
    .dk-suggest {
      background: #21262d; border: 1px solid #30363d; border-radius: 8px;
      color: #8b949e; font-size: 12px; cursor: pointer; padding: 7px 12px;
      text-align: left; transition: all 0.2s; width: 100%;
    }
    .dk-suggest:hover { border-color: #238636; color: #e6edf3; background: #1a3a2a22; }
    @media (max-width: 420px) {
      #dk-chat-window { width: calc(100vw - 32px); right: 16px; bottom: 80px; }
    }
  `;

  // Inject CSS
  var style = document.createElement('style');
  style.textContent = css;
  document.head.appendChild(style);

  // Inject HTML
  var html = `
    <button id="dk-chat-btn" title="AI Assistant">
      🤖
      <div id="dk-chat-badge"></div>
    </button>
    <div id="dk-chat-window">
      <div class="dk-chat-header">
        <div>
          <div class="dk-chat-title">🤖 Drone Kurye AI</div>
          <div class="dk-chat-subtitle">Ask about drone status, deliveries & more</div>
        </div>
        <button class="dk-chat-close" onclick="dkChatToggle()">✕</button>
      </div>
      <div class="dk-chat-messages" id="dk-chat-messages">
        <div class="dk-msg dk-msg-bot">
          Hello! I'm your Drone Kurye AI assistant. I have access to live telemetry data. Ask me anything about the drone status, deliveries, or flight data!
        </div>
        <div style="display:flex;flex-direction:column;gap:6px;margin-top:4px">
          <button class="dk-suggest" onclick="dkSuggest(this)">🔋 What is the current battery level?</button>
          <button class="dk-suggest" onclick="dkSuggest(this)">📍 Where is the drone right now?</button>
          <button class="dk-suggest" onclick="dkSuggest(this)">🚁 What is the current flight mode?</button>
        </div>
      </div>
      <div class="dk-limit-bar" id="dk-limit-bar" style="display:none">
        Free plan: <span id="dk-msg-count">0</span>/5 messages used.
        <a href="/login.html">Upgrade to Premium</a> for unlimited access.
      </div>
      <div class="dk-chat-input-row">
        <textarea class="dk-chat-input" id="dk-chat-input" placeholder="Ask about drone status..." rows="1"
          onkeydown="if(event.key==='Enter'&&!event.shiftKey){event.preventDefault();dkChatSend()}"
          oninput="this.style.height='auto';this.style.height=this.scrollHeight+'px'"></textarea>
        <button class="dk-chat-send" id="dk-chat-send" onclick="dkChatSend()">➤</button>
      </div>
    </div>
  `;

  var container = document.createElement('div');
  container.innerHTML = html;
  document.body.appendChild(container);

  // ── Functions ────────────────────────────────────────────────────────────
  window.dkChatToggle = function() {
    isOpen = !isOpen;
    document.getElementById('dk-chat-window').classList.toggle('open', isOpen);
    document.getElementById('dk-chat-badge').style.display = 'none';
    if (isOpen) document.getElementById('dk-chat-input').focus();
  };

  document.getElementById('dk-chat-btn').addEventListener('click', window.dkChatToggle);

  window.dkChatSend = async function() {
    var input = document.getElementById('dk-chat-input');
    var msg = input.value.trim();
    if (!msg || isLoading) return;

    // Append user message
    appendMsg(msg, 'user');
    input.value = '';
    input.style.height = 'auto';
    history.push({ role: 'user', content: msg });

    // Show typing indicator
    isLoading = true;
    document.getElementById('dk-chat-send').disabled = true;
    var typingEl = appendTyping();

    try {
      var token = localStorage.getItem('accessToken');
      var res = await fetch('/api/Chat/send', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': 'Bearer ' + token
        },
        body: JSON.stringify({ message: msg, history: history.slice(-10) })
      });

      typingEl.remove();

      if (!res.ok) {
        appendMsg('Sorry, something went wrong. Please try again.', 'bot');
        return;
      }

      var data = await res.json();
      appendMsg(data.reply, 'bot');
      history.push({ role: 'assistant', content: data.reply });

      // Update limit bar for guests
      var user = JSON.parse(localStorage.getItem('user') || '{}');
      if (user.role === 'Guest') {
        var count = history.filter(function(h){ return h.role === 'user'; }).length;
        document.getElementById('dk-limit-bar').style.display = 'block';
        document.getElementById('dk-msg-count').textContent = count;
        if (data.limited) {
          document.getElementById('dk-chat-input').disabled = true;
          document.getElementById('dk-chat-send').disabled = true;
        }
      }

    } catch(e) {
      typingEl.remove();
      appendMsg('Connection error. Please check your internet connection.', 'bot');
    } finally {
      isLoading = false;
      if (!document.getElementById('dk-chat-input').disabled)
        document.getElementById('dk-chat-send').disabled = false;
    }
  };

  function appendMsg(text, type) {
    var el = document.createElement('div');
    el.className = 'dk-msg dk-msg-' + type;
    el.textContent = text;
    var msgs = document.getElementById('dk-chat-messages');
    msgs.appendChild(el);
    msgs.scrollTop = msgs.scrollHeight;
    return el;
  }

  function appendTyping() {
    var el = document.createElement('div');
    el.className = 'dk-msg dk-msg-bot dk-typing';
    el.innerHTML = '<span></span><span></span><span></span>';
    var msgs = document.getElementById('dk-chat-messages');
    msgs.appendChild(el);
    msgs.scrollTop = msgs.scrollHeight;
    return el;
  }

  // Show badge if window is closed and new message arrives
  // (unused here but hook is ready)
  window.dkSuggest = function(btn) {
    var text = btn.textContent.trim().replace(/^[^ ]+ /, '');
    // Remove suggestion buttons after first use
    var suggests = document.querySelectorAll('.dk-suggest');
    suggests.forEach(function(s){ s.parentElement.style.display='none'; });
    document.getElementById('dk-chat-input').value = text;
    dkChatSend();
  };

})();
