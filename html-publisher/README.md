# HTML 文库发布器

Windows 10 / 11 双击 `HTML文库发布器.exe`。使用系统 .NET Framework 4.8，编译产物不包含 .NET 运行时，无需启动 HTTP 服务器。

1. 仓库默认填写 `333-abc/manual`，连接后会列出已有分类。
2. 选择分类，也可以直接输入新分类名称。
3. 点击「选择 HTML」或把文件拖入窗口，支持同时选择多个文件。
4. 点「上传并发布」。同一分类中有同名且内容不同的文件时会提示更新。
5. 程序会显示上传结果并自动查询网站发布状态，成功后点「打开在线文库」。

程序优先使用本机 Git Credential Manager 已保存的 GitHub 授权。可在「授权设置」中改用细粒度 Personal Access Token，选择目标仓库，并授予 Contents 读写权限和 Actions 只读权限。Token 会由 Windows 当前用户加密，保存在 EXE 同目录的 `HTML文库发布器.settings.json`，迁移到其他 Windows 账号后需要重新授权。

上传调用 GitHub Git Database API，整个批次与文档元数据在一次提交中生效。文件以分块方式读取和 Base64 编码，单个 HTML 最大 25 MB。程序会跳过字节相同的文件，并保留已导入文档的标题与 ID。

上传过程中遇到网络中断可以重试。如果分支出现并发提交，程序会要求重新检查后上传。已经提交成功的文件不会重复提交。网站发布由仓库的 GitHub Actions 完成，关闭发布器后仍会继续。

开发时在 PowerShell 执行 `./build.ps1` 即可编译，只使用 Windows 自带编译器和 .NET Framework 类库。
