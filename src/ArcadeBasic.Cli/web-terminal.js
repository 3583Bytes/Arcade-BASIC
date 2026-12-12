(() => {
  const output = document.getElementById("output");
  const portSelect = document.getElementById("port");
  const status = document.getElementById("status");
  const connectButton = document.getElementById("connect");
  const clearButton = document.getElementById("clear");
  const form = document.getElementById("line");
  const input = document.getElementById("input");

  let socket = null;
  let currentPort = 0;
  let lastPorts = "";

  const setStatus = (text, kind) => {
    status.textContent = text;
    status.className = "status" + (kind ? " " + kind : "");
  };

  const append = (text) => {
    output.textContent += text;
    if (output.textContent.length > 250000) {
      output.textContent = output.textContent.slice(-200000);
    }
    output.scrollTop = output.scrollHeight;
  };

  const closeSocket = () => {
    if (!socket) return;
    const old = socket;
    socket = null;
    try { old.close(); } catch (_) { /* already closed */ }
  };

  const ports = async () => {
    try {
      const response = await fetch("/ports", { cache: "no-store" });
      if (!response.ok) throw new Error("HTTP " + response.status);
      const list = await response.json();
      const key = list.join(",");
      if (key === lastPorts) return;
      lastPorts = key;
      const selected = Number(portSelect.value) || currentPort;
      portSelect.replaceChildren();
      for (const port of list) {
        const option = document.createElement("option");
        option.value = String(port);
        option.textContent = String(port);
        portSelect.appendChild(option);
      }
      if (list.length === 0) {
        const option = document.createElement("option");
        option.value = "";
        option.textContent = "no listener";
        portSelect.appendChild(option);
        portSelect.disabled = true;
        connectButton.disabled = true;
        if (socket) {
          closeSocket();
          setStatus("disconnected", "off");
        }
        return;
      }
      portSelect.disabled = false;
      connectButton.disabled = false;
      if (list.includes(selected)) portSelect.value = String(selected);
      if (!socket && list.length === 1) connect();
    } catch (error) {
      setStatus("page error", "off");
      append("\n[terminal page: " + error.message + "]\n");
    }
  };

  const connect = () => {
    const port = Number(portSelect.value);
    if (!Number.isInteger(port) || port < 1 || port > 65535) return;
    closeSocket();
    currentPort = port;
    const scheme = location.protocol === "https:" ? "wss" : "ws";
    const next = new WebSocket(scheme + "://" + location.host + "/ws?port=" + port);
    socket = next;
    setStatus("connecting", "");
    next.addEventListener("open", () => {
      if (socket !== next) return;
      setStatus("connected to " + port, "on");
      input.focus();
    });
    next.addEventListener("message", (event) => {
      if (socket === next && typeof event.data === "string") append(event.data);
    });
    next.addEventListener("close", () => {
      if (socket !== next) return;
      socket = null;
      setStatus("disconnected", "off");
    });
    next.addEventListener("error", () => {
      if (socket === next) setStatus("connection failed", "off");
    });
  };

  connectButton.addEventListener("click", connect);
  portSelect.addEventListener("change", () => {
    if (socket) connect();
  });
  clearButton.addEventListener("click", () => {
    output.textContent = "";
    input.focus();
  });
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    if (!socket || socket.readyState !== WebSocket.OPEN) return;
    const line = input.value;
    if (line.length > 65536) {
      append("[line is too long; not sent]\n");
      return;
    }
    socket.send(line);
    input.value = "";
    input.focus();
  });

  ports();
  setInterval(ports, 3000);
})();
