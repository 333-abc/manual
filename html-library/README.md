# HTML 文库

支持全文检索、按目录分类、原文件下载和全屏阅读。页面与原版文库使用同一个 Logo。

## 在线发布

把本目录的源码和 documents 文件夹提交到 GitHub 仓库。在仓库的 Settings → Pages → Source 中选择 GitHub Actions。发布工作流会生成站点并发布。仓库为 `333-abc/manual` 时，访问地址为 `https://333-abc.github.io/manual/library/`。

GitHub 免费账号的 Pages 使用公开仓库，文档和搜索索引公开可读。上传前请检查文档内容。

## 增加文档和分类

把 HTML 文件放入 `documents/分类名/文件名.html`，提交到 main 分支。例如 `documents/通信资料/新手册.html`。工作流会读取网页标题并自动更新分类和全文搜索索引。已有分类可在 GitHub 文件列表里打开对应文件夹，再用 Add file → Upload files 上传 HTML。

修改文件所在的分类文件夹即可更改分类。`metadata.json` 记录了旧版文库导入的标题和 ID，用于保留旧文档链接。新上传文档的 ID 由相对路径生成，移动或重命名新文档后链接会变化。

页面中的文档 ID 链接可直接分享。点击「全屏阅读」只显示 HTML 网页，按 Esc 退出。部分手机浏览器全屏 API 有限制，会自动隐藏文库导航，底部「退出纯网页阅读」可返回。

## 离线阅读

下载构建后的站点包，解压后双击 `index.html`。离线版也能检索和分类，无需 EXE、VPN 或本地 HTTP 服务。网页引用的外部资源需要联网。

也可以下载整个源码，在电脑安装 Python 3.10 或更新版本后执行 `python html-library/build.py`，然后双击 `html-library/public/index.html`。只使用 Python 标准库，无第三方依赖。

从旧版 Windows 文库导入可执行 `python html-library/build.py --import-library "E:\tool-faq\HTML"`。该命令会复制 HTML，原数据目录保留。
