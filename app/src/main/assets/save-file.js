(() => {
  if (window.__studioDownload) return;
  let port, active, reply;
  addEventListener('message', e => {
    if (e.data !== 'studio-save-channel' || !e.ports.length || e.source !== null && e.source !== window) return;
    port = e.ports[0];
    port.onmessage = e => { if (reply) { const next = reply; reply = null; next(e.data); } };
  });
  function send(command) {
    return new Promise((resolve,reject) => {
      reply = value => value === 'ok' ? resolve() : reject(new Error(value));
      port.postMessage(JSON.stringify(command));
    });
  }
  async function save(url,name) {
    if (!port || active) return;
    const target = new URL(url,location.href);
    if (!(target.protocol === 'data:' || target.origin === location.origin)) return;
    active = true;
    try {
      const response = await fetch(target.href);
      if (!response.ok) throw new Error('קריאת הקובץ נכשלה');
      const blob = await response.blob();
      await send({op:'save',name:name || 'download',type:blob.type,size:blob.size});
      for (let pos=0; pos<blob.size; pos+=32768) {
        const bytes = new Uint8Array(await blob.slice(pos,pos+32768).arrayBuffer());
        await send({op:'chunk',data:btoa(String.fromCharCode(...bytes))});
      }
      await send({op:'finish'});
    } catch(e) { if (port) port.postMessage('{"op":"abort"}'); console.warn(String(e)); }
    finally {active = false;}
  }
  window.__studioDownload = save;
  const click = HTMLAnchorElement.prototype.click;
  function downloadable(a) {return a && a.href && (a.hasAttribute('download') || /^(blob:|data:)/.test(a.href));}
  HTMLAnchorElement.prototype.click = function() {
    if (downloadable(this) && port) {save(this.href,this.download);return;}
    return click.call(this);
  };
  document.addEventListener('click',e=>{
    const a=e.target.closest && e.target.closest('a[href]');
    if (!e.defaultPrevented && downloadable(a) && port) {e.preventDefault();save(a.href,a.download);}
  });
})();