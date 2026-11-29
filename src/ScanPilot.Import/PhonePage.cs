namespace ScanPilot.Import;

/// <summary>The page the phone shows: take or pick photos, they upload one by one with a tick each.</summary>
internal static class PhonePage
{
    public const string Html = """
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>ScanPilot</title>
        <style>
          :root { color-scheme: light dark; --accent: #0067c0; }
          body { font-family: system-ui, -apple-system, "Segoe UI", sans-serif; margin: 0; padding: 24px; max-width: 520px; margin-inline: auto; }
          h1 { font-size: 22px; margin: 0 0 4px; }
          p { margin: 0 0 20px; opacity: .75; }
          label.button { display: block; text-align: center; padding: 18px; border-radius: 12px; font-size: 18px; font-weight: 600; margin-bottom: 12px; cursor: pointer; }
          .primary { background: var(--accent); color: white; }
          .secondary { border: 2px solid var(--accent); color: var(--accent); }
          input { display: none; }
          ul { list-style: none; padding: 0; margin: 20px 0 0; }
          li { padding: 10px 0; border-bottom: 1px solid #8884; display: flex; justify-content: space-between; gap: 12px; }
          .ok { color: #0f7b0f; } .fail { color: #c42b1c; }
        </style>
        </head>
        <body>
          <h1>ScanPilot</h1>
          <p>Photos you take here go straight to ScanPilot on your PC.</p>
          <label class="button primary">📷 Take a photo<input id="camera" type="file" accept="image/*" capture="environment"></label>
          <label class="button secondary">🖼️ Choose photos or PDF<input id="pick" type="file" accept="image/*,application/pdf" multiple></label>
          <ul id="list"></ul>
        <script>
          const list = document.getElementById('list');
          async function send(file) {
            const li = document.createElement('li');
            li.innerHTML = '<span></span><span>Sending…</span>';
            li.firstChild.textContent = file.name || 'Photo';
            list.prepend(li);
            try {
              const r = await fetch('upload?name=' + encodeURIComponent(file.name || 'photo'), {
                method: 'POST', body: file, headers: { 'Content-Type': file.type || 'image/jpeg' } });
              li.lastChild.textContent = r.ok ? '✓ Sent' : '✗ Not sent';
              li.lastChild.className = r.ok ? 'ok' : 'fail';
            } catch (e) {
              li.lastChild.textContent = '✗ PC not reachable'; li.lastChild.className = 'fail';
            }
          }
          for (const id of ['camera', 'pick']) {
            document.getElementById(id).addEventListener('change', async e => {
              for (const f of e.target.files) { await send(f); }
              e.target.value = '';
            });
          }
        </script>
        </body>
        </html>
        """;
}
