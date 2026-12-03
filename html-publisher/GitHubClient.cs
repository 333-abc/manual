using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace HtmlPublisher
{
    internal sealed class UploadItem
    {
        public string LocalPath;
        public string RemotePath;
        public string Hash;
        public string PreviousHash;
    }

    internal sealed class UploadPlan
    {
        public string Head;
        public string Tree;
        public string MetadataHash;
        public readonly List<UploadItem> Files = new List<UploadItem>();
        public readonly List<string> Categories = new List<string>();
        public int Unchanged;
        public int Replaced { get { return Files.Count(file => file.PreviousHash != null); } }
    }

    internal sealed class Publication
    {
        public bool Finished;
        public bool Success;
        public string Message;
        public string Url;
    }

    internal sealed class ApiException : Exception
    {
        public readonly int Code;
        public ApiException(int code, string message) : base(message) { Code = code; }
    }

    internal sealed class CommitOutcomeUnknownException : Exception
    {
        public CommitOutcomeUnknownException(string message) : base(message) { }
    }

    internal sealed class GitHubClient : IDisposable
    {
        public const string Branch = "main";
        public const string DocumentRoot = "html-library/documents/";
        public const string MetadataPath = "html-library/metadata.json";
        public const string Workflow = "html-library-pages.yml";
        public const long MaximumFileSize = 25 * 1024 * 1024;

        private readonly HttpClient http;
        private readonly string repository;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        public GitHubClient(string repository, string token)
        {
            if (!Regex.IsMatch(repository, @"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z"))
                throw new ArgumentException("仓库请填写为 用户名/仓库名，例如 333-abc/manual。");
            if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("GitHub 授权为空。");
            this.repository = repository;
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(90) };
            http.BaseAddress = new Uri("https://api.github.com/");
            http.DefaultRequestHeaders.UserAgent.ParseAdd("HtmlLibraryPublisher/1.0");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        }

        private string Api(string path) { return "repos/" + repository + "/" + path; }

        internal static Dictionary<string, object> Object(object value) { return (Dictionary<string, object>)value; }
        internal static string Text(Dictionary<string, object> value, string key)
        {
            object found;
            return value.TryGetValue(key, out found) && found != null ? Convert.ToString(found, CultureInfo.InvariantCulture) : "";
        }

        private async Task<Dictionary<string, object>> RequestAsync(string method, string route, object body, CancellationToken stop)
        {
            using (var message = new HttpRequestMessage(new HttpMethod(method), route))
            {
                var content = body as HttpContent;
                if (content != null) message.Content = content;
                else if (body != null) message.Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json");
                using (var response = await http.SendAsync(message, stop))
                {
                    string text = await response.Content.ReadAsStringAsync();
                    if (!response.IsSuccessStatusCode)
                    {
                        string detail = "";
                        try { detail = Text(Object(json.DeserializeObject(text)), "message"); } catch (ArgumentException) { }
                        int code = (int)response.StatusCode;
                        string reason = code == 401 ? "GitHub 授权已失效，请检查授权设置。" :
                            code == 403 ? "GitHub 拒绝访问。请检查仓库写入权限或 API 调用额度。" :
                            code == 404 ? "GitHub 找不到仓库、分支或文件，请检查仓库设置和授权。" :
                            "GitHub 请求失败。";
                        throw new ApiException(code, reason + "\nHTTP " + code + (detail.Length == 0 ? "" : "  " + detail));
                    }
                    return Object(json.DeserializeObject(text));
                }
            }
        }

        public async Task<UploadPlan> PlanAsync(IEnumerable<string> paths, string category, CancellationToken stop)
        {
            category = ValidateCategory(category);
            var reference = await RequestAsync("GET", Api("git/ref/heads/" + Branch), null, stop);
            string head = Text(Object(reference["object"]), "sha");
            var commit = await RequestAsync("GET", Api("git/commits/" + head), null, stop);
            string treeHash = Text(Object(commit["tree"]), "sha");
            var tree = await RequestAsync("GET", Api("git/trees/" + treeHash + "?recursive=1"), null, stop);
            if (tree.ContainsKey("truncated") && (bool)tree["truncated"])
                throw new InvalidOperationException("仓库文件列表超出 GitHub 的单次查询范围，请为文库使用较小的独立仓库。");
            var entries = ((IEnumerable)tree["tree"]).Cast<object>().Select(Object).ToArray();
            if (!entries.Any(entry => Text(entry, "path") == "html-library/build.py"))
                throw new InvalidOperationException("这个仓库里尚未安装 HTML 文库发布源码。请选择已经配置好的文库仓库。");
            var blobs = entries.Where(entry => Text(entry, "type") == "blob")
                .ToDictionary(entry => Text(entry, "path"), entry => Text(entry, "sha"), StringComparer.Ordinal);
            var plan = new UploadPlan { Head = head, Tree = treeHash };
            blobs.TryGetValue(MetadataPath, out plan.MetadataHash);
            plan.Categories.AddRange(entries.Select(entry => Text(entry, "path")).Where(path => path.StartsWith(DocumentRoot, StringComparison.Ordinal))
                .Select(path => path.Substring(DocumentRoot.Length).Split('/')).Where(parts => parts.Length > 1)
                .Select(parts => parts[0]).Distinct().OrderBy(name => name, StringComparer.CurrentCulture));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                stop.ThrowIfCancellationRequested();
                var file = new FileInfo(path);
                if (!file.Exists || file.Length == 0 || file.Length > MaximumFileSize)
                    throw new ArgumentException("文件不存在、为空或超过 25 MB：" + file.Name);
                if (!new[] { ".htm", ".html" }.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException("请选择 HTML 文件：" + file.Name);
                string remote = DocumentRoot + category + "/" + file.Name;
                if (!seen.Add(remote)) throw new ArgumentException("同一批次中有重名文件：" + file.Name);
                string hash = await Task.Run(() => GitHash(file.FullName), stop);
                string previous;
                blobs.TryGetValue(remote, out previous);
                if (previous == hash) { plan.Unchanged++; continue; }
                plan.Files.Add(new UploadItem { LocalPath = file.FullName, RemotePath = remote, Hash = hash, PreviousHash = previous });
            }
            return plan;
        }

        public static string ValidateCategory(string category)
        {
            category = category.Trim();
            if (category.Length == 0) category = "未分类";
            if (category.Length > 50 || category == "." || category == ".." || category.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException("分类名称请使用 1～50 个有效文件名字符，不能包含斜杠。");
            return category;
        }

        public static string GitHash(string path)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var hash = SHA1.Create())
            {
                byte[] header = Encoding.ASCII.GetBytes("blob " + stream.Length.ToString(CultureInfo.InvariantCulture) + "\0");
                hash.TransformBlock(header, 0, header.Length, null, 0);
                byte[] buffer = new byte[65536];
                int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) != 0) hash.TransformBlock(buffer, 0, count, null, 0);
                hash.TransformFinalBlock(new byte[0], 0, 0);
                return BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        public async Task<string> PublishAsync(UploadPlan plan, Action<string> progress, Action<string> beforeCommit, CancellationToken stop)
        {
            if (plan.Files.Count == 0) return plan.Head;
            var metadata = new Dictionary<string, object>();
            if (plan.MetadataHash != null)
            {
                var blob = await RequestAsync("GET", Api("git/blobs/" + plan.MetadataHash), null, stop);
                metadata = Object(json.DeserializeObject(Encoding.UTF8.GetString(Convert.FromBase64String(Text(blob, "content")))));
            }
            var tree = new List<object>();
            foreach (var file in plan.Files)
            {
                progress("正在上传 " + Path.GetFileName(file.LocalPath));
                using (var stream = File.Open(file.LocalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var blob = await RequestAsync("POST", Api("git/blobs"), new BlobContent(stream), stop);
                    string sha = Text(blob, "sha");
                    // 用 Git blob 哈希核验上传字节，文件在检查后变化时停止提交。
                    if (sha != file.Hash) throw new IOException("文件内容已变化或上传校验失败，请重新选择：" + Path.GetFileName(file.LocalPath));
                    tree.Add(new { path = file.RemotePath, mode = "100644", type = "blob", sha = sha });
                }
                string relative = file.RemotePath.Substring(DocumentRoot.Length);
                object existing;
                var item = metadata.TryGetValue(relative, out existing) ? Object(existing) : new Dictionary<string, object>();
                if (!item.ContainsKey("id")) item["id"] = Guid.NewGuid().ToString();
                item["fileName"] = Path.GetFileName(file.LocalPath);
                item["updated"] = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture);
                metadata[relative] = item;
            }
            var metaBlob = await RequestAsync("POST", Api("git/blobs"), new { content = json.Serialize(metadata), encoding = "utf-8" }, stop);
            tree.Add(new { path = MetadataPath, mode = "100644", type = "blob", sha = Text(metaBlob, "sha") });
            progress("文件已校验，正在提交仓库…");
            var newTree = await RequestAsync("POST", Api("git/trees"), new { base_tree = plan.Tree, tree = tree }, stop);
            var commit = await RequestAsync("POST", Api("git/commits"), new
            {
                message = "Upload " + plan.Files.Count + " HTML document(s) from desktop publisher",
                tree = Text(newTree, "sha"), parents = new[] { plan.Head }
            }, stop);
            string commitSha = Text(commit, "sha");
            beforeCommit(commitSha);
            bool resultUncertain = false;
            try
            {
                // 单次快进更新让整批文档与元数据同时生效，保留并发提交。
                await RequestAsync("PATCH", Api("git/refs/heads/" + Branch), new { sha = commitSha, force = false }, stop);
            }
            catch (ApiException e)
            {
                if (e.Code == 409 || e.Code == 422)
                    throw new InvalidOperationException("上传期间仓库出现了新提交。请点击上传重试，程序会重新检查最新文件。");
                throw;
            }
            catch (Exception e)
            {
                if (!(e is HttpRequestException) && !(e is OperationCanceledException)) throw;
                resultUncertain = true;
            }
            if (resultUncertain)
            {
                // 网络中断可能发生在服务器已更新分支之后，先核对提交是否可达。
                using (var verify = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                {
                    try
                    {
                        var comparison = await RequestAsync("GET", Api("compare/" + commitSha + "..." + Branch), null, verify.Token);
                        string status = Text(comparison, "status");
                        if (status == "ahead" || status == "identical") return commitSha;
                    }
                    catch (Exception) { }
                }
                throw new CommitOutcomeUnknownException("网络中断，提交结果暂未确认。可用「刷新发布状态」检查。提交编号 " + commitSha);
            }
            return commitSha;
        }

        public async Task<Publication> GetPublicationAsync(string commit, CancellationToken stop)
        {
            string query = "actions/workflows/" + Workflow + "/runs?branch=" + Branch + "&per_page=5";
            if (!string.IsNullOrEmpty(commit)) query += "&head_sha=" + Uri.EscapeDataString(commit);
            var result = await RequestAsync("GET", Api(query), null, stop);
            var runs = ((IEnumerable)result["workflow_runs"]).Cast<object>().Select(Object).ToArray();
            string actionsUrl = "https://github.com/" + repository + "/actions";
            if (runs.Length == 0)
            {
                if (!string.IsNullOrEmpty(commit))
                {
                    var comparison = await RequestAsync("GET", Api("compare/" + commit + "..." + Branch), null, stop);
                    string relationship = Text(comparison, "status");
                    if (relationship != "ahead" && relationship != "identical")
                        return new Publication { Finished = true, Message = "该提交尚未进入 main 分支，可重新上传。", Url = actionsUrl };
                }
                return new Publication { Message = "已提交，等待 GitHub 启动发布…", Url = actionsUrl };
            }
            var run = runs[0];
            bool finished = Text(run, "status") == "completed";
            bool success = finished && Text(run, "conclusion") == "success";
            return new Publication
            {
                Finished = finished, Success = success, Url = Text(run, "html_url"),
                Message = success ? "发布成功，在线文库已更新。" : finished ? "发布未成功（" + Text(run, "conclusion") + "），可打开发布日志查看。" : "GitHub 正在构建并发布网页…"
            };
        }

        public string Website { get { var parts = repository.Split('/'); return "https://" + parts[0] + ".github.io/" + parts[1] + "/library/"; } }
        public string ActionsUrl { get { return "https://github.com/" + repository + "/actions"; } }
        public void Dispose() { http.Dispose(); }
    }

    internal sealed class BlobContent : HttpContent
    {
        private readonly Stream file;
        private static readonly byte[] Prefix = Encoding.ASCII.GetBytes("{\"encoding\":\"base64\",\"content\":\"");
        private static readonly byte[] Suffix = Encoding.ASCII.GetBytes("\"}");

        public BlobContent(Stream file)
        {
            this.file = file;
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override bool TryComputeLength(out long length)
        {
            length = Prefix.Length + ((file.Length + 2) / 3) * 4 + Suffix.Length;
            return true;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context)
        {
            await stream.WriteAsync(Prefix, 0, Prefix.Length);
            // 按块编码，避免将整个 HTML 和 Base64 副本同时放进内存。
            using (var base64 = new CryptoStream(stream, new ToBase64Transform(), CryptoStreamMode.Write, true))
            {
                await file.CopyToAsync(base64, 65536);
                base64.FlushFinalBlock();
            }
            await stream.WriteAsync(Suffix, 0, Suffix.Length);
        }
    }
}
