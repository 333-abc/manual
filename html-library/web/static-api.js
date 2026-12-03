'use strict';

// 直接读取静态索引，兼容 GitHub Pages 子目录以及双击离线打开。
window.staticLibraryApi = async (url, options = {}) => {
  options.signal?.throwIfAborted();
  const parsed = new URL(url, 'https://library.invalid');
  const documents = window.LIBRARY_CATALOG?.documents;
  if (!documents) throw new Error('文库索引加载失败，请重新下载完整站点文件。');
  const detail = parsed.pathname.match(/^\/api\/documents\/([a-f\d-]{36})$/i);
  if (detail) {
    const doc = documents.find(item => item.id === detail[1]);
    if (!doc) throw new Error('文档不存在或已被删除。');
    return { doc, preview: './' + doc.path, download: './' + doc.path };
  }
  const query = parsed.searchParams.get('q') || '';
  const category = parsed.searchParams.get('category') || '';
  const terms = query.trim().toLocaleLowerCase().split(/\s+/u).filter(Boolean);
  const counts = new Map();
  const found = [];
  for (const doc of documents) {
    counts.set(doc.category, (counts.get(doc.category) || 0) + 1);
    if (category && doc.category !== category) continue;
    const fields = [doc.title, doc.fileName, doc.category, doc.text].map(text => text.toLocaleLowerCase());
    if (!terms.every(term => fields.some(text => text.includes(term)))) continue;
    const positions = terms.map(term => fields[3].indexOf(term)).filter(position => position >= 0);
    let start = Math.max(0, Math.min(...positions, doc.text.length) - 32);
    if (positions.length === 0) start = 0;
    const excerpt = Array.from(doc.text.slice(start)).slice(0, 112).join('');
    const snippet = (start > 0 ? '…' : '') + excerpt + (start + excerpt.length < doc.text.length ? '…' : '');
    found.push({ ...doc, snippet });
  }
  return {
    total: documents.length,
    categories: [...counts].sort(([a], [b]) => a.localeCompare(b, 'zh-CN')).map(([name, count]) => ({ name, count })),
    documents: found,
  };
};
