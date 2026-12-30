'use strict';

const byId = id => document.getElementById(id);
const staticMode = document.documentElement.dataset.mode === 'static';
const manage = document.documentElement.dataset.mode === 'admin';
const search = byId('search');
const preview = byId('preview');
// PixelDesk remains sandboxed; only its explicit, user-initiated clipboard
// writes and explicit paste actions are delegated to the secure top-level page.
const pixelDeskId = '93f89f6c-660b-4a34-8251-a6b270da4654';
function pixelDeskOpen() { return staticMode && activeDoc?.id === pixelDeskId && preview.dataset.document === pixelDeskId && !byId('reader').hidden; }
let pixelDeskReady = false;
let pendingImages = [];
function pixelDeskRoute() { return staticMode && location.hash.toLowerCase() === '#doc=' + pixelDeskId; }
function relayPixelDeskImage(image) {
  if (!pixelDeskRoute() || !(image instanceof Blob) || !image.type.startsWith('image/') || image.size > 300 * 1024 * 1024) return;
  if (pixelDeskOpen() && pixelDeskReady) preview.contentWindow.postMessage({type:'pixeldesk:paste-image',image}, '*');
  else pendingImages = [...pendingImages.slice(-3),image];
}
// A paste event is already a user-authorized clipboard operation; no browser
// clipboard-read permission is necessary for Ctrl+V on the library shell.
document.addEventListener('paste', event => {
  if (!pixelDeskRoute() || dialog.open) return;
  const data = event.clipboardData;
  const image = [...(data?.items || [])].find(i => i.kind === 'file' && i.type.startsWith('image/'))?.getAsFile() || [...(data?.files || [])].find(f => f.type.startsWith('image/'));
  if (!image) return;
  event.preventDefault();relayPixelDeskImage(image);
}, true);
window.addEventListener('message', async event => {
  if (event.source !== preview.contentWindow || event.origin !== 'null' || !pixelDeskOpen() || !pixelDeskRoute()) return;
  if (event.data?.type === 'pixeldesk:ready') {
    pixelDeskReady = true;
    const queued = pendingImages;pendingImages=[];for(const image of queued)relayPixelDeskImage(image);
    if (document.activeElement === document.body || document.activeElement === preview) {
      preview.focus({preventScroll:true});preview.contentWindow.postMessage({type:'pixeldesk:focus'}, '*');
    }
    return;
  }
  if (event.data?.type !== 'pixeldesk:paste-read' || !event.ports[0]) return;
  const port = event.ports[0];
  try {
    // Only the user's explicit click on Paste initiates a privileged read.
    if (!navigator.userActivation?.isActive || !navigator.clipboard?.read) throw Error('请使用 Ctrl+V 粘贴图片');
    const items = await navigator.clipboard.read();let image;
    for (const item of items) { const type = item.types.find(t=>t.startsWith('image/'));if(type){image=await item.getType(type);break} }
    if (!image || image.size > 300 * 1024 * 1024) throw Error('剪贴板没有可用图片');
    if (!pixelDeskOpen() || !pixelDeskRoute()) throw Error('编辑器已关闭');
    port.postMessage({image});
  } catch (error) { port.postMessage({error:error.message}); }
  finally { port.close(); }
});
window.addEventListener('message', async event => {
  const message = event.data;
  if (event.source !== preview.contentWindow || !pixelDeskOpen() || event.origin !== 'null' || message?.type !== 'pixeldesk:clipboard' || !event.ports[0]) return;
  const port = event.ports[0];
  const kind = message.kind;
  let timer;
  try {
    if (!['image/png', 'text/plain'].includes(kind) || !navigator.userActivation?.isActive || !navigator.clipboard) throw new Error('请在当前工具中主动点击复制');
    const dataPromise = new Promise((resolve, reject) => {
      timer = setTimeout(() => reject(new Error('复制数据超时')), 6500);
      port.onmessage = e => {
        const data = e.data?.data;
        if (kind === 'image/png' && data instanceof Blob && data.type === 'image/png' && data.size > 0 && data.size <= 300 * 1024 * 1024) resolve(data);
        else if (kind === 'text/plain' && typeof data === 'string' && data.length <= 1000000) resolve(data);
        else reject(new Error('剪贴板数据格式不支持'));
      };
    });
    // Start the write before asynchronous canvas encoding completes, so that
    // the clipboard request keeps the originating keyboard/click activation.
    if (kind === 'image/png') {
      if (!window.ClipboardItem) throw new Error('当前浏览器不支持复制图片');
      await navigator.clipboard.write([new ClipboardItem({'image/png': dataPromise})]);
    } else {
      await navigator.clipboard.writeText(await dataPromise);
    }
    port.postMessage({ok: true});
  } catch (error) {
    port.postMessage({ok: false, error: error.message});
  } finally { clearTimeout(timer); port.close(); }
});
function requestPixelDeskCopy(event) {
  const selected = window.getSelection();
  if (!pixelDeskOpen() || dialog.open || event.target.closest?.('input, textarea, select, [contenteditable]') || (selected && !selected.isCollapsed && selected.toString())) return;
  // Even when the library toolbar has focus, copy targets the editor canvas.
  event.preventDefault();
  preview.contentWindow.postMessage({type:'pixeldesk:copy-request'}, '*');
}
document.addEventListener('keydown', event => {
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'c') requestPixelDeskCopy(event);
});
document.addEventListener('copy', requestPixelDeskCopy, true);
const dialog = byId('editor');
const form = byId('form');
const file = byId('file');
const titleField = byId('title');
const categoryField = byId('category');
const formError = byId('form-error');
const save = byId('save');
const remove = byId('delete');
const notice = byId('notice');
const keyPattern = /^[a-f0-9]{48}$/;
let key = '';
let activeCategory = '';
let categories = [];
let activeDoc = null;
let editing = null;
let saving = false;
let searchRequest;
let readRequest;
let timer;
let noticeTimer;

const [fragmentKey, startId] = staticMode ? ['', ''] : location.hash.slice(1).split('/');
try {
  if (keyPattern.test(fragmentKey)) {
    key = fragmentKey;
    sessionStorage.setItem('library-key', key);
  } else {
    key = sessionStorage.getItem('library-key') || '';
  }
} catch { key = keyPattern.test(fragmentKey) ? fragmentKey : ''; }
if (keyPattern.test(fragmentKey)) history.replaceState(null, '', location.pathname + (startId ? '#doc=' + startId : ''));

function node(tag, text = '', className = '') {
  const item = document.createElement(tag);
  if (text) item.textContent = text;
  if (className) item.className = className;
  return item;
}

function icon(path) {
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('viewBox', '0 0 24 24');
  svg.setAttribute('aria-hidden', 'true');
  const shape = document.createElementNS(ns, 'path');
  shape.setAttribute('d', path);
  svg.append(shape);
  return svg;
}

function highlight(target, value, query) {
  const terms = query.trim().split(/\s+/u).filter(Boolean);
  if (terms.length === 0) { target.textContent = value; return; }
  const escaped = terms.map(word => word.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
  const matches = value.matchAll(new RegExp(escaped.join('|'), 'giu'));
  let last = 0;
  for (const match of matches) {
    target.append(value.slice(last, match.index), node('mark', match[0]));
    last = match.index + match[0].length;
  }
  target.append(value.slice(last));
}

function size(bytes) {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}

async function api(url, options = {}) {
  if (staticMode) return window.staticLibraryApi(url, options);
  const headers = new Headers(options.headers);
  headers.set('Authorization', `Bearer ${key}`);
  const response = await fetch(url, { ...options, headers, cache: 'no-store' });
  if (!response.ok) {
    const info = await response.json().catch(() => ({}));
    const fallback = response.status === 404 ? '文档不存在或已被删除。' : `请求失败（${response.status}）。`;
    throw new Error(info.error || fallback);
  }
  return response.status === 204 ? null : response.json();
}

function toast(text) {
  clearTimeout(noticeTimer);
  notice.textContent = text;
  notice.hidden = false;
  noticeTimer = setTimeout(() => { notice.hidden = true; }, 4500);
}

function paintCategories(total) {
  const selected = document.activeElement?.dataset.category;
  const nav = byId('categories');
  nav.replaceChildren();
  byId('category-options').replaceChildren();
  for (const { name, count } of [{ name: '', count: total }, ...categories]) {
    const button = node('button', '', 'category');
    button.type = 'button';
    button.dataset.category = name;
    button.setAttribute('aria-pressed', String(name === activeCategory));
    button.append(node('span', name || '全部文档'), node('span', String(count)));
    button.addEventListener('click', () => { activeCategory = name; refresh(); });
    nav.append(button);
    if (selected === name) button.focus();
    if (name) {
      const option = node('option');
      option.value = name;
      byId('category-options').append(option);
    }
  }
}

function card(doc, query) {
  const button = node('button', '', 'card');
  button.type = 'button';
  const badge = node('span', '', 'file-icon');
  badge.append(icon('M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8zm0 0v6h6M9 12l-2 2 2 2m6-4 2 2-2 2'));
  const content = node('span', '', 'card-content');
  const title = node('span', '', 'card-title');
  highlight(title, doc.title, query);
  const meta = node('span', '', 'card-meta');
  const filename = node('span');
  highlight(filename, doc.fileName, query);
  meta.append(node('span', doc.category, 'tag'), filename, node('span', size(doc.size)));
  content.append(title, meta);
  if (doc.snippet) {
    const excerpt = node('span', '', 'excerpt');
    highlight(excerpt, doc.snippet, query);
    content.append(excerpt);
  }
  const arrow = icon('M4 12h15m-6-6 6 6-6 6');
  arrow.classList.add('arrow');
  button.append(badge, content, arrow);
  button.addEventListener('click', () => { location.hash = 'doc=' + doc.id; });
  return button;
}

async function refresh() {
  searchRequest?.abort();
  const request = new AbortController();
  searchRequest = request;
  const results = byId('results');
  if (!staticMode && !keyPattern.test(key)) {
    results.replaceChildren(node('p', manage ? '请从服务器窗口打开本机文库。' : '请使用包含访问密钥的完整分享链接。', 'empty'));
    search.disabled = true;
    return;
  }
  const query = search.value.trim();
  try {
    const params = new URLSearchParams({ q: query, category: activeCategory });
    const data = await api('/api/documents?' + params, { signal: request.signal });
    if (request.signal.aborted) return;
    categories = data.categories;
    if (activeCategory && !categories.some(c => c.name === activeCategory)) {
      activeCategory = '';
      return refresh();
    }
    paintCategories(data.total);
    byId('result-title').textContent = activeCategory || '全部文档';
    byId('count').textContent = `${data.documents.length} 份文档`;
    const cards = data.documents.map(doc => card(doc, query));
    if (cards.length === 0) cards.push(node('p', query ? '未找到符合条件的文档。' : manage ? '文库为空，可上传 HTML 文件。' : '文库里还没有文档。', 'empty'));
    results.replaceChildren(...cards);
  } catch (error) {
    if (!request.signal.aborted) results.replaceChildren(node('p', error.message, 'empty'));
  }
}

async function showRoute() {
  readRequest?.abort();
  const id = location.hash.match(/^#doc=([a-f\d-]{36})$/i)?.[1];
  if (id !== pixelDeskId) { pixelDeskReady = false; pendingImages = []; }
  if (!id || (!staticMode && !keyPattern.test(key))) {
    exitFocus();
    activeDoc = null;
    preview.removeAttribute('src');
    byId('reader').hidden = true;
    byId('library').hidden = false;
    document.title = 'HTML 文库';
    return;
  }
  const request = new AbortController();
  readRequest = request;
  try {
    const data = await api('/api/documents/' + id, { signal: request.signal });
    if (request.signal.aborted) return;
    activeDoc = data.doc;
    byId('reader-title').textContent = activeDoc.title;
    byId('reader-meta').textContent = `${activeDoc.category} · ${activeDoc.fileName}`;
    byId('edit').hidden = !manage;
    preview.setAttribute('sandbox', staticMode && id === pixelDeskId ? 'allow-scripts allow-downloads' : 'allow-scripts');
    if (preview.dataset.document !== id || !preview.hasAttribute('src')) { pixelDeskReady = false; preview.src = staticMode && id === pixelDeskId ? data.preview + '?v=20261230-paint5' : data.preview; }
    preview.dataset.document = id;
    byId('library').hidden = true;
    byId('reader').hidden = false;
    document.title = activeDoc.title + ' · HTML 文库';
  } catch (error) {
    if (request.signal.aborted) return;
    toast(error.message);
    back();
  }
}

function back() {
  if (location.hash) history.replaceState(null, '', location.pathname);
  showRoute();
}

function exitFocus() {
  document.body.classList.remove('focus-reading');
  byId('exit-focus').hidden = true;
}

byId('fullscreen').addEventListener('click', async () => {
  if (!activeDoc) return;
  document.body.classList.add('focus-reading');
  byId('exit-focus').hidden = false;
  try {
    // 对网页本身进入全屏，文库导航和浏览器工具栏一起隐藏。
    await preview.requestFullscreen();
  } catch {
    toast('已隐藏文库导航。可用浏览器全屏键进一步隐藏地址栏。');
  }
});
byId('exit-focus').addEventListener('click', exitFocus);
document.addEventListener('fullscreenchange', () => {
  if (!document.fullscreenElement) exitFocus();
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && !document.fullscreenElement) exitFocus();
});

function showEditor(doc = null) {
  editing = doc;
  form.reset();
  formError.hidden = true;
  byId('file-field').hidden = !!doc;
  file.required = !doc;
  titleField.required = !!doc;
  titleField.value = doc?.title || '';
  categoryField.value = doc?.category || activeCategory;
  byId('dialog-title').textContent = doc ? '编辑文档信息' : '上传 HTML';
  save.textContent = doc ? '保存' : '上传';
  remove.hidden = !doc;
  dialog.showModal();
}

function setBusy(busy) {
  saving = busy;
  for (const input of form.querySelectorAll('input, button')) input.disabled = busy;
}

function displayFormError(error) {
  formError.textContent = error.message;
  formError.hidden = false;
}

form.addEventListener('submit', async event => {
  event.preventDefault();
  if (saving) return;
  const data = new FormData(form);
  const original = editing;
  setBusy(true);
  formError.hidden = true;
  try {
    const doc = original
      ? await api('/api/documents/' + original.id, { method: 'PATCH', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ title: titleField.value, category: categoryField.value }) })
      : await api('/api/documents', { method: 'POST', body: data });
    dialog.close();
    if (original) {
      await showRoute();
      toast('已保存文档信息。');
    } else {
      activeCategory = doc.category;
      search.value = '';
      back();
      toast('HTML 文件已上传。');
    }
    await refresh();
  } catch (error) { displayFormError(error); }
  finally { setBusy(false); }
});

remove.addEventListener('click', async () => {
  if (!editing || saving || !confirm(`确定删除「${editing.title}」？`)) return;
  setBusy(true);
  try {
    await api('/api/documents/' + editing.id, { method: 'DELETE' });
    dialog.close();
    back();
    toast('文档已删除。');
    await refresh();
  } catch (error) { displayFormError(error); }
  finally { setBusy(false); }
});

byId('download').addEventListener('click', async () => {
  const doc = activeDoc;
  if (!doc) return;
  try {
    const data = await api('/api/documents/' + doc.id);
    const link = node('a');
    link.href = data.download;
    link.download = doc.fileName;
    link.click();
  } catch (error) { toast(error.message); }
});

search.addEventListener('input', () => {
  searchRequest?.abort();
  clearTimeout(timer);
  timer = setTimeout(refresh, 180);
});
byId('home').addEventListener('click', back);
byId('back').addEventListener('click', back);
byId('upload').addEventListener('click', () => showEditor());
byId('edit').addEventListener('click', () => { if (activeDoc) showEditor(activeDoc); });
byId('close').addEventListener('click', () => dialog.close());
byId('cancel').addEventListener('click', () => dialog.close());
dialog.addEventListener('cancel', event => { if (saving) event.preventDefault(); });
window.addEventListener('hashchange', showRoute);
byId('mode').lastElementChild.textContent = manage ? '本机管理' : staticMode ? '在线文库' : '只读访问';
byId('upload').hidden = !manage || !keyPattern.test(key);
refresh();
showRoute();
