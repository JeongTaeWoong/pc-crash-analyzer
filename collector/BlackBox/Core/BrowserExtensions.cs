using System.Globalization;
using System.Text.Json;

namespace BlackBox.Core;

/// <summary>
/// 브라우저에 설치된 확장 프로그램의 목록을 읽는다 (2026-12-04, 읽기만 — 상시 수집이 아니다).
///
/// 왜: 확장 프로그램이 코어 하나를 계속 쓰는 사례에서 수집기는 "msedge 의 확장 프로세스"까지만 적는다(ProcessRole). 어느 확장인지는
/// 명령줄에 없다. 브라우저의 프로필 폴더에 설치된 확장의 목록(이름 · 설치 · 갱신 시각)이 있다.
///
/// 언제: 상시 수집하지 않는다. 정태웅 결정(12/4 08시, docs/handoff.md 7절 13번): "기본은 읽지 않다가, 브라우저 문제가 생겼을 때
/// 조회 허용을 요청한다." 그래서 이 코드는 덤프에서 부르지 않는다 — 읽기 전용 모드 `BlackBox --list-browser-extensions` 로만 돈다.
/// 그 모드는 엔진이 "확장 목록을 읽으면 좁힐 수 있다"(follow_up.observe)고 청하고, 화면이 사용자에게 허락을 받은 뒤 실행기가
/// `--allow-observe browser_extensions` 로 부를 때만 실행된다.
///
/// 읽는 파일은 Chromium 프로필의 둘뿐이다: `User Data\&lt;프로필&gt;\Preferences` · `Secure Preferences` 의 extensions.settings, 그리고
/// 이름 · 판을 얻으려고 확장 자신의 manifest.json(설치된 것은 프로필의 Extensions 폴더, 압축을 풀어 올린 것은 그 경로)과
/// 이름이 "__MSG_…__" 일 때 그 확장의 _locales 메시지 파일. 방문 기록 · 쿠키 · 그 밖의 파일은 열지 않는다.
/// 경로는 결과에 적지 않는다. 파일은 쓰지 않는다.
///
/// Chromium 이 Preferences 에 적는 값의 뜻(설치 위치 번호, install_time 의 단위)은 Chromium 소스의 정의를 옮긴 것이다 — 실제 PC 의
/// 프로필로는 확인하지 않았다(허락 없이 이 PC 의 프로필을 읽지 않는다). 시험은 그 모양을 흉내 낸 파일로만 했다(BrowserExtensionsTests).
/// </summary>
public static class BrowserExtensions
{
    /// <summary>브라우저 → LOCALAPPDATA 아래의 User Data 폴더.</summary>
    public static readonly IReadOnlyDictionary<string, string> UserDataDirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = @"Google\Chrome\User Data",
        ["edge"] = @"Microsoft\Edge\User Data",
        ["brave"] = @"BraveSoftware\Brave-Browser\User Data",
        ["vivaldi"] = @"Vivaldi\User Data",
        ["whale"] = @"Naver\Naver Whale\User Data",
    };

    /// <summary>"all" 이면 다섯 브라우저 모두. 모르는 이름이면 그 이름 하나를 "unavailable" 로 낸다.</summary>
    public static object ReadAll(string which, string localAppData, DateTimeOffset mark)
    {
        var names = which.Equals("all", StringComparison.OrdinalIgnoreCase) ? UserDataDirs.Keys.ToList() : new List<string> { which.ToLowerInvariant() };
        var browsers = new List<object>();
        foreach (var b in names)
        {
            if (!UserDataDirs.TryGetValue(b, out var rel))
            {
                browsers.Add(new { browser = b, profiles = Array.Empty<object>(), status = "unavailable", reason = "모르는 브라우저 이름입니다(chrome · edge · brave · vivaldi · whale · all)." });
                continue;
            }
            browsers.Add(ReadBrowser(b, Path.Combine(localAppData, rel), mark));
        }
        return new { browsers };
    }

    /// <summary>브라우저 하나: User Data 아래의 "Default" · "Profile N" 프로필마다 확장 목록.</summary>
    public static object ReadBrowser(string browser, string userDataDir, DateTimeOffset mark)
    {
        if (!Directory.Exists(userDataDir))
            return new { browser, profiles = Array.Empty<object>(), status = "unavailable", reason = "이 PC 에 이 브라우저의 사용자 데이터 폴더가 없습니다." };
        var profiles = new List<object>();
        var errors = new List<string>();
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(userDataDir).ToList(); }
        catch (Exception ex) { return new { browser, profiles = Array.Empty<object>(), status = "unavailable", reason = $"{ex.GetType().Name}: {ex.Message}" }; }
        foreach (var dir in dirs.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(dir);
            if (!(name.Equals("Default", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                var (extensions, skipped) = ReadProfile(dir, mark);
                profiles.Add(new { profile = name, extensions, skipped_builtin = skipped });
            }
            catch (Exception ex) { errors.Add($"{name}: {ex.GetType().Name}: {ex.Message}"); }
        }
        if (profiles.Count == 0)
            return new { browser, profiles, status = "unavailable", reason = errors.Count > 0 ? string.Join("; ", errors) : "읽을 프로필(Default · Profile N)이 없습니다." };
        return new { browser, profiles, status = "ok", reason = errors.Count > 0 ? "일부 프로필을 읽지 못함: " + string.Join("; ", errors) : "" };
    }

    public sealed record Extension(string id, string name, string? version, bool? enabled, string location, string? installed_at, double? days_before_mark);

    /// <summary>프로필 하나. 반환: (사용자에게 보일 확장, 건너뛴 내장 · 이름 없는 것의 수).</summary>
    public static (List<Extension> Extensions, int Skipped) ReadProfile(string profileDir, DateTimeOffset mark)
    {
        // 같은 확장이 두 파일에 나뉘어 있을 수 있다(판에 따라 Secure Preferences 쪽에 있다) — 키별로 합친다(뒤의 값이 앞을 채운다)
        var settings = new Dictionary<string, Dictionary<string, JsonElement>>(StringComparer.Ordinal);
        bool anyFile = false;
        foreach (var file in new[] { "Preferences", "Secure Preferences" })
        {
            string p = Path.Combine(profileDir, file);
            if (!File.Exists(p)) continue;
            anyFile = true;
            using var doc = JsonDocument.Parse(ReadShared(p));
            if (!doc.RootElement.TryGetProperty("extensions", out var ex) || ex.ValueKind != JsonValueKind.Object) continue;
            if (!ex.TryGetProperty("settings", out var st) || st.ValueKind != JsonValueKind.Object) continue;
            foreach (var e in st.EnumerateObject())
            {
                if (e.Value.ValueKind != JsonValueKind.Object) continue;
                if (!settings.TryGetValue(e.Name, out var merged)) settings[e.Name] = merged = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                foreach (var f in e.Value.EnumerateObject()) merged[f.Name] = f.Value.Clone();
            }
        }
        if (!anyFile) throw new FileNotFoundException("Preferences 파일이 없습니다");

        var list = new List<Extension>();
        int skipped = 0;
        foreach (var (id, s) in settings.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            int loc = s.TryGetValue("location", out var l) && l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out int li) ? li : -1;
            bool fromStore = s.TryGetValue("from_webstore", out var fw) && fw.ValueKind == JsonValueKind.True;
            string location = Location(loc, fromStore);
            if (location == "component") { skipped++; continue; }

            JsonElement? manifest = s.TryGetValue("manifest", out var mf) && mf.ValueKind == JsonValueKind.Object ? mf : null;
            string? extDir = ExtensionDir(profileDir, id, s, location);
            manifest ??= ReadManifest(extDir);
            string? name = manifest is { } m && m.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String ? nm.GetString() : null;
            string? version = manifest is { } m2 && m2.TryGetProperty("version", out var vv) && vv.ValueKind == JsonValueKind.String ? vv.GetString() : null;
            if (name != null && name.StartsWith("__MSG_", StringComparison.Ordinal) && name.EndsWith("__", StringComparison.Ordinal))
                name = Localize(extDir, manifest, name[6..^2]) ?? name;
            if (string.IsNullOrWhiteSpace(name)) { skipped++; continue; }   // 이름을 알 수 없는 것(지워졌거나 내장)

            // 12/4 11:30: 게스트의 실제 Edge 프로필에는 두 확장 모두 install_time 이 없었다. 새 판의 Chromium 은 first_install_time ·
            // last_update_time 을 쓴다(이 두 이름은 Chromium 소스의 정의 — 실제 프로필에서 본 것은 아니다, 미확인). 셋 가운데 있는 것을 읽고,
            // "며칠 전"은 가장 최근의 설치 · 갱신으로 센다.
            DateTimeOffset? Read(string key) => FileTimeMicros(s.TryGetValue(key, out var v0) ? v0 : (JsonElement?)null);
            DateTimeOffset? installed = Read("install_time") ?? Read("first_install_time");
            DateTimeOffset? updated = Read("last_update_time");
            DateTimeOffset? latest = installed is { } i0 && updated is { } u0 ? (i0 > u0 ? i0 : u0) : installed ?? updated;
            double? days = latest is { } t ? Math.Round((mark - t).TotalDays, 1) : null;
            list.Add(new Extension(id, name, version, Enabled(s), location,
                installed?.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture), days));
        }
        return (list, skipped);
    }

    /// <summary>
    /// Chromium 의 설치 위치 번호(ManifestLocation)를 말로. 1 = 내부(웹 스토어 등에서 받은 CRX), 2 · 3 · 6 = 외부 설치,
    /// 4 = 압축을 풀어 올린 것, 5 · 10 = 브라우저 내장, 7 · 9 = 정책, 8 = 명령줄(--load-extension). 그 밖은 other.
    /// </summary>
    public static string Location(int code, bool fromStore) => code switch
    {
        1 => fromStore ? "store" : "other",
        2 or 3 or 6 => "external",
        4 => "unpacked",
        5 or 10 => "component",
        7 or 9 => "policy",
        8 => "command_line",
        _ => "other",
    };

    /// <summary>켜져 있는가: 예전 판은 state(1 = 켬), 새 판은 disable_reasons(없거나 0 · 빈 배열 = 켬). 둘 다 없으면 모른다(null).</summary>
    public static bool? Enabled(IReadOnlyDictionary<string, JsonElement> s)
    {
        if (s.TryGetValue("state", out var st) && st.ValueKind == JsonValueKind.Number && st.TryGetInt32(out int v)) return v == 1;
        if (s.TryGetValue("disable_reasons", out var dr))
        {
            if (dr.ValueKind == JsonValueKind.Number && dr.TryGetInt64(out long n)) return n == 0;
            if (dr.ValueKind == JsonValueKind.Array) return dr.GetArrayLength() == 0;
        }
        return null;
    }

    /// <summary>install_time: 1601-01-01 UTC 부터의 마이크로초(문자열 또는 숫자). 읽지 못하면 null.</summary>
    public static DateTimeOffset? FileTimeMicros(JsonElement? e)
    {
        if (e is not { } v) return null;
        long micros;
        if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var a)) micros = a;
        else if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var b)) micros = b;
        else return null;
        if (micros <= 0 || micros > long.MaxValue / 10) return null;
        try { return new DateTimeOffset(DateTime.FromFileTimeUtc(micros * 10)).ToLocalTime(); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>
    /// 확장의 폴더: 압축을 풀어 올린 것 · 명령줄로 올린 것은 Preferences 의 path(그 폴더 자체), 설치된 것은 &lt;프로필&gt;\Extensions\&lt;id&gt;\&lt;판&gt;
    /// (판 폴더가 여럿이면 이름순 마지막). 없으면 null.
    /// </summary>
    private static string? ExtensionDir(string profileDir, string id, IReadOnlyDictionary<string, JsonElement> s, string location)
    {
        if ((location is "unpacked" or "command_line") && s.TryGetValue("path", out var p) && p.ValueKind == JsonValueKind.String
            && p.GetString() is { Length: > 0 } path && Path.IsPathRooted(path) && Directory.Exists(path))
            return path;
        string root = Path.Combine(profileDir, "Extensions", id);
        if (!Directory.Exists(root)) return null;
        return Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.Ordinal).LastOrDefault();
    }

    private static JsonElement? ReadManifest(string? dir)
    {
        if (dir == null) return null;
        string p = Path.Combine(dir, "manifest.json");
        if (!File.Exists(p)) return null;
        try { using var doc = JsonDocument.Parse(ReadShared(p), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); return doc.RootElement.Clone(); }
        catch { return null; }
    }

    /// <summary>"__MSG_이름__" → 그 확장의 기본 언어(default_locale) 메시지. 키는 대소문자를 가리지 않는다.</summary>
    private static string? Localize(string? dir, JsonElement? manifest, string key)
    {
        if (dir == null || manifest is not { } m || !m.TryGetProperty("default_locale", out var dl) || dl.ValueKind != JsonValueKind.String) return null;
        string p = Path.Combine(dir, "_locales", dl.GetString() ?? "", "messages.json");
        if (!File.Exists(p)) return null;
        try
        {
            using var doc = JsonDocument.Parse(ReadShared(p), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            foreach (var e in doc.RootElement.EnumerateObject())
                if (e.Name.Equals(key, StringComparison.OrdinalIgnoreCase) && e.Value.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                    return msg.GetString();
        }
        catch { }
        return null;
    }

    /// <summary>브라우저가 켜져 있어도 읽을 수 있게 공유 모드로 연다(읽기만).</summary>
    private static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        return r.ReadToEnd();
    }
}
