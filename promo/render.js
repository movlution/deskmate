// Render promo.html frame by frame.
// node render.js stills <outDir> 1 9.5 19 ...   -> PNG snapshots at given seconds
// node render.js events <out.json>               -> dump sound-event timeline
// node render.js video <out.mp4> [audio.wav]     -> full MP4 at 30 fps via ffmpeg
const { chromium } = require('playwright');
const { spawn } = require('child_process');
const fs = require('fs'), path = require('path');

const HTML = 'file:///' + path.resolve(__dirname, 'promo.html').replace(/\\/g, '/') + '?render=1';
const FPS = 30;
const [mode, out, ...rest] = process.argv.slice(2);

(async () => {
  const browser = await chromium.launch(process.env.CHROME ? { executablePath: process.env.CHROME } : {});
  const page = await browser.newPage({ viewport: { width: 1920, height: 1080 } });
  page.on('pageerror', e => console.error('PAGE ERROR', e.message));
  await page.goto(HTML);
  await page.evaluate(() => window.ready);
  await page.addStyleTag({ content: 'canvas{width:1920px!important;height:1080px!important;margin:0!important}' });
  const shot = async t => { await page.evaluate(t => window.draw(t), t); return page.screenshot({ type: 'png' }); };

  if (mode === 'events') {
    fs.writeFileSync(out, JSON.stringify(await page.evaluate(() => ({ dur: window.DUR, events: window.EVENTS }))));
  } else if (mode === 'stills') {
    fs.mkdirSync(out, { recursive: true });
    for (const t of rest) fs.writeFileSync(path.join(out, `t${t}.png`), await shot(+t));
  } else if (mode === 'video') {
    const dur = await page.evaluate(() => window.DUR), n = Math.round(dur * FPS);
    const args = ['-y', '-f', 'image2pipe', '-framerate', String(FPS), '-i', '-'];
    if (rest[0]) args.push('-i', rest[0]);
    args.push('-c:v', 'libx264', '-preset', 'slow', '-crf', '17', '-pix_fmt', 'yuv420p', '-movflags', '+faststart');
    if (rest[0]) args.push('-c:a', 'aac', '-b:a', '192k', '-shortest');
    args.push(out);
    const ff = spawn('ffmpeg', args, { stdio: ['pipe', 'ignore', 'inherit'] });
    for (let f = 0; f < n; f++) {
      const buf = await shot(f / FPS);
      if (!ff.stdin.write(buf)) await new Promise(r => ff.stdin.once('drain', r));
      if (f % 150 === 0) console.log(`frame ${f}/${n}`);
    }
    ff.stdin.end();
    await new Promise(r => ff.on('close', r));
  }
  await browser.close();
})();
