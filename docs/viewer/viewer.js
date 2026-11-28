const model = document.querySelector('#model');
const viewport = document.querySelector('#viewport');
const status = document.querySelector('#status');
const progress = document.querySelector('#progress');
const rotate = document.querySelector('#rotate');
const reset = document.querySelector('#reset');
const fullscreen = document.querySelector('#fullscreen');
const download = document.querySelector('#download');
const sampleURL = 'models/siuranella-centre.glb';
let localURL = null;
let ready = false;
let selection = 0;

function message(text, error = false) {
  status.textContent = text;
  status.classList.toggle('error', error);
  status.hidden = !text;
}
function setRotation(enabled) {
  model.autoRotate = enabled;
  rotate.setAttribute('aria-pressed', String(enabled));
}
function resetView() {
  model.resetTurntableRotation();
  model.cameraOrbit = '0deg 80deg 105%';
  model.cameraTarget = 'auto auto auto';
  model.fieldOfView = '35deg';
}
function beginLoad(source, name, isSample) {
  ready = false;
  setRotation(false);
  [reset, rotate, fullscreen].forEach(button => { button.disabled = true; });
  progress.hidden = false;
  progress.value = 0;
  message('Loading model…');
  document.querySelector('#model-name').textContent = name;
  model.alt = `3D model of ${name}`;
  model.poster = isSample ? 'models/siuranella-centre.png' : '';
  download.href = source;
  download.download = isSample ? 'siuranella-centre.glb' : name;
  resetView();
  model.src = source;
}
async function openFile(file) {
  if (!file) return;
  const ticket = ++selection;
  try {
    if (!file.name.toLowerCase().endsWith('.glb')) throw new Error('Choose a .glb file.');
    if (file.size > 100 * 1024 * 1024) throw new Error('Choose a GLB smaller than 100 MB.');
    const header = new DataView(await file.slice(0, 12).arrayBuffer());
    if (header.byteLength !== 12 || header.getUint32(0, true) !== 0x46546c67 ||
        header.getUint32(4, true) !== 2 || header.getUint32(8, true) !== file.size) {
      throw new Error('This file is not a complete GLB 2.0 model.');
    }
    if (ticket !== selection) return;
    const previous = localURL;
    localURL = URL.createObjectURL(file);
    beginLoad(localURL, file.name, false);
    if (previous) URL.revokeObjectURL(previous);
  } catch (error) {
    if (ticket === selection) message(error.message || 'Could not open this model.', true);
  }
}

model.addEventListener('progress', event => { progress.value = event.detail.totalProgress; });
model.addEventListener('load', () => {
  ready = true;
  progress.hidden = true;
  message('');
  [reset, rotate, fullscreen].forEach(button => { button.disabled = false; });
});
model.addEventListener('error', () => {
  progress.hidden = true;
  message('Could not load the model. Try another GLB or reload the sample.', true);
});
reset.addEventListener('click', () => { if (ready) { setRotation(false); resetView(); } });
rotate.addEventListener('click', () => { if (ready) setRotation(!model.autoRotate); });
fullscreen.addEventListener('click', async () => {
  try {
    if (document.fullscreenElement) await document.exitFullscreen();
    else if (viewport.requestFullscreen) await viewport.requestFullscreen();
    else message('Fullscreen is unavailable in this browser.');
  } catch { message('Fullscreen is unavailable in this browser.'); }
});
document.querySelector('#open-model').addEventListener('change', event => {
  openFile(event.target.files[0]);
  event.target.value = '';
});
document.querySelector('#sample').addEventListener('click', () => {
  ++selection;
  if (localURL === null && ready) { message(''); setRotation(false); resetView(); return; }
  const previous = localURL;
  localURL = null;
  beginLoad(sampleURL, 'Siuranella Centre', true);
  if (previous) URL.revokeObjectURL(previous);
});
for (const event of ['dragenter', 'dragover']) viewport.addEventListener(event, e => {
  e.preventDefault();
  viewport.classList.add('dragging');
});
viewport.addEventListener('dragleave', () => viewport.classList.remove('dragging'));
viewport.addEventListener('drop', e => {
  e.preventDefault();
  viewport.classList.remove('dragging');
  openFile(e.dataTransfer.files[0]);
});
window.addEventListener('beforeunload', () => { if (localURL) URL.revokeObjectURL(localURL); });
try {
  await import('./vendor/model-viewer-4.1.0.min.js');
} catch {
  message('The viewer could not start. Serve this folder over HTTP and use a browser with WebGL.', true);
}
