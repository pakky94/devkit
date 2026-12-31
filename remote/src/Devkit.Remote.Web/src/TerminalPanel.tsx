import { useEffect, useRef, useState } from 'react';
import { Terminal } from '@xterm/xterm';
import { FitAddon } from '@xterm/addon-fit';
import '@xterm/xterm/css/xterm.css';

const api = '/remote/v1';

type Props = {
  cwd: string;
  shellId?: string | null;
  onShellId?: (shellId: string | null) => void;
  onClose: () => void;
};

export default function TerminalPanel({ cwd, shellId: savedShellId = null, onShellId, onClose }: Props) {
  const hostRef = useRef<HTMLDivElement | null>(null);
  const terminalRef = useRef<Terminal | null>(null);
  const [status, setStatus] = useState('Connecting…');

  useEffect(() => {
    const terminal = new Terminal({
      convertEol: true,
      cursorBlink: true,
      fontFamily: '"DM Mono", ui-monospace, monospace',
      fontSize: 12,
      theme: {
        background: '#202a23',
        foreground: '#dce6db',
        cursor: '#b7d2b2',
        selectionBackground: '#59745c',
      },
      scrollback: 3000,
    });
    const fit = new FitAddon();
    terminal.loadAddon(fit);
    if (!hostRef.current) return;
    terminal.open(hostRef.current);
    terminalRef.current = terminal;
    const fitTerminal = () => {
      try { fit.fit(); } catch {}
    };
    const resizeObserver = new ResizeObserver(fitTerminal);
    resizeObserver.observe(hostRef.current);

    let active = true;
    let retryTimer: ReturnType<typeof setTimeout> | undefined;
    let retryCount = 0;
    let shellId = savedShellId;
    let socket: WebSocket | undefined;
    const socketRef: { current: WebSocket | null } = { current: null };
    const onData = terminal.onData(data => {
      if (socketRef.current?.readyState === WebSocket.OPEN) {
        socketRef.current.send(JSON.stringify({ type: 'input', data }));
      }
    });
    const onResize = terminal.onResize(({ cols, rows }) => {
      if (socketRef.current?.readyState === WebSocket.OPEN) {
        socketRef.current.send(JSON.stringify({ type: 'resize', cols, rows }));
      }
    });

    function connect() {
      if (!active) return;
      const url = new URL(`${api}/terminal`, location.href);
      url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
      url.searchParams.set('cwd', cwd);
      socket = new WebSocket(url, 'devkit.remote.v1');
      socketRef.current = socket;
      socket.onopen = () => {
        if (!active || socket !== socketRef.current) return;
        setStatus('Attaching…');
        socket.send(JSON.stringify({ type: 'attach', ...(shellId ? { id: shellId } : {}) }));
        fitTerminal();
        socket.send(JSON.stringify({ type: 'resize', cols: terminal.cols, rows: terminal.rows }));
      };
      socket.onmessage = event => {
        if (!active || socket !== socketRef.current) return;
        try {
          const frame = JSON.parse(event.data);
          if (frame.id && frame.id !== shellId) {
            shellId = frame.id;
            onShellId?.(frame.id);
          }
          if (frame.type === 'attached') {
            setStatus('Connected');
            terminal.focus();
          }
          if (frame.type === 'output' || frame.type === 'data' || frame.type === 'terminal') {
            const output = frame.data ?? frame.text ?? '';
            fitTerminal();
            terminal.write(output, () => terminal.refresh(0, terminal.rows - 1));
          }
          if (frame.type === 'error') {
            setStatus(frame.message || 'Terminal error');
            terminal.writeln(`\r\n[${frame.message || 'Terminal error'}]`);
            if (shellId && frame.message === 'Unknown terminal or cwd mismatch.') {
              shellId = null;
              onShellId?.(null);
              socket.close();
            }
          }
          if (frame.type === 'exit') {
            setStatus('Shell exited');
            terminal.writeln('\r\n[Shell exited]');
          }
        } catch {
          terminal.write(String(event.data));
        }
      };
      socket.onerror = () => {
        if (active && socket === socketRef.current) setStatus('Connection error');
      };
      socket.onclose = () => {
        if (!active || socket !== socketRef.current) return;
        if (retryCount >= 5) {
          setStatus('Disconnected — retry limit reached');
          return;
        }
        const delay = Math.min(700 * (2 ** retryCount), 8000);
        retryCount += 1;
        setStatus(`Disconnected — retrying in ${Math.ceil(delay / 1000)}s`);
        retryTimer = setTimeout(connect, delay);
      };
    }

    connect();
    return () => {
      active = false;
      clearTimeout(retryTimer);
      resizeObserver.disconnect();
      onData.dispose();
      onResize.dispose();
      if (socketRef.current) {
        socketRef.current.onclose = null;
        socketRef.current.close();
      }
      socketRef.current = null;
      terminal.dispose();
      if (terminalRef.current === terminal) terminalRef.current = null;
    };
  }, [cwd]);

  return (
    <section className="terminal-panel" aria-label="Interactive terminal">
      <header className="terminal-panel-head">
        <div className="terminal-panel-title">
          <span className={`terminal-connection-dot ${status === 'Connected' ? 'connected' : ''}`} />
          <strong>Terminal</strong>
          <span className="terminal-cwd">{cwd}</span>
          <span className="terminal-status" role="status">{status}</span>
        </div>
        <button className="terminal-close" onClick={onClose} aria-label="Close terminal">×</button>
      </header>
      <div className="terminal-surface" ref={hostRef} onClick={() => terminalRef.current?.focus()} />
      <p className="terminal-note">{status === 'Connected' ? 'Connected to the host terminal.' : 'Terminal input is unavailable until the host connection is established.'}</p>
    </section>
  );
}
