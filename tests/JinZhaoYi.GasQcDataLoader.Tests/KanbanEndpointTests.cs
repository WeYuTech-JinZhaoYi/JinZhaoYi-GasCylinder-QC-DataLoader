using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using JinZhaoYi.GasQcDataLoader.DataModels;
using JinZhaoYi.GasQcDataLoader.Services.Interface;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace JinZhaoYi.GasQcDataLoader.Tests;

public sealed class KanbanEndpointTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Defaults_to_today_and_thirty_day_window()
    {
        var repository = new StubKanbanRepository();
        await using var factory = new KanbanApiFactory(repository, apiEnabled: true);
        using var client = factory.CreateClient();

        var payload = await client.GetFromJsonAsync<JsonElement>("/api/kanban");

        repository.Calls.Should().ContainSingle().Which.Should().Be((new DateTime(2026, 12, 10), new DateTime(2026, 11, 11)));
        payload.GetProperty("date").GetString().Should().Be("20261210");
        payload.GetProperty("windowStartDate").GetString().Should().Be("20261111");
        payload.GetProperty("lookbackDays").GetInt32().Should().Be(30);
        payload.GetProperty("imports").GetProperty("portRows").GetInt32().Should().Be(36);
        payload.GetProperty("pending").GetProperty("lotCount").GetInt32().Should().Be(1);
        payload.GetProperty("qc").GetProperty("day").GetProperty("fail").GetInt32().Should().Be(1);
        payload.GetProperty("todo").GetProperty("qcFailLots")[0].GetProperty("failDesc").GetString().Should().Be("濃度超出上下限");
        payload.GetProperty("todo").GetProperty("importErrorCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Accepts_explicit_date_and_days()
    {
        var repository = new StubKanbanRepository();
        await using var factory = new KanbanApiFactory(repository, apiEnabled: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/kanban?date=20261124&days=7");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        repository.Calls.Should().ContainSingle().Which.Should().Be((new DateTime(2026, 11, 24), new DateTime(2026, 11, 18)));
    }

    [Theory]
    [InlineData("/api/kanban?date=2026-12-10", "date must use yyyyMMdd format.")]
    [InlineData("/api/kanban?days=0", "days must be between 1 and 365.")]
    [InlineData("/api/kanban?days=366", "days must be between 1 and 365.")]
    public async Task Rejects_invalid_query_without_reading_database(string url, string message)
    {
        var repository = new StubKanbanRepository();
        await using var factory = new KanbanApiFactory(repository, apiEnabled: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(url);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        payload.GetProperty("message").GetString().Should().Be(message);
        repository.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Api_is_not_registered_when_download_api_is_disabled_but_page_is_still_served()
    {
        var repository = new StubKanbanRepository();
        await using var factory = new KanbanApiFactory(repository, apiEnabled: false);
        using var client = factory.CreateClient();

        using var apiResponse = await client.GetAsync("/api/kanban");
        using var pageResponse = await client.GetAsync("/kanban.html");

        apiResponse.StatusCode.Should().Be(HttpStatusCode.NotFound);
        repository.Calls.Should().BeEmpty();
        pageResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await pageResponse.Content.ReadAsStringAsync()).Should().Contain("kanban.js");
    }

    [Fact]
    public async Task Page_has_every_element_the_script_renders_into_and_follows_shared_visual_spec()
    {
        await using var factory = new KanbanApiFactory(new StubKanbanRepository(), apiEnabled: true);
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/kanban.html");
        var script = await client.GetStringAsync("/kanban.js");
        var css = await client.GetStringAsync("/kanban.css");

        var ids = Regex.Matches(script, "\\$\\(\"([A-Za-z]+)\"\\)")
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToArray();
        ids.Should().NotBeEmpty();
        foreach (var id in ids)
        {
            html.Should().Contain($"id=\"{id}\"", because: $"kanban.js renders into #{id}");
        }

        // 規格第 3 版：傳統工廠看板。深藍頁首＋格線表格，左欄上下兩塊、右欄一塊，狀態只用色字。
        html.Should().Contain("href=\"kanban.css\"").And.NotContain("href=\"styles.css\"");
        html.Should().Contain("<header class=\"top\">")
            .And.Contain("<table class=\"sum\">")
            .And.Contain("class=\"col col-split\"");
        Regex.Matches(html, "<section class=\"block\">").Should().HaveCount(3);
        var captions = Regex.Matches(html, "<div class=\"cap\">([^<]+)<")
            .Select(match => match.Groups[1].Value)
            .ToArray();
        captions.Should().Equal("待計算批號", "待處理事項", "當日 QC 判定");
        html.Should().Contain("<th class=\"w-type\">類型</th>");

        // 頁首白底，下緣一條 4px 深藍粗線。
        css.Should().Contain("border-bottom: 4px solid #1d3c6e");

        // logo 和作業頁一模一樣：同一張圖、同一個 class、同一組規則；路徑用相對路徑，IIS 子應用程式（/JinZhaoYi.GasQcDataLoader）下才找得到。
        html.Should().Contain("<img class=\"brand-logo\" src=\"image/jinzhaoyi-logo-cropped.jpg\"");
        var styles = await client.GetStringAsync("/styles.css");
        RuleBody(css, ".brand-logo").Should().Be(RuleBody(styles, ".brand-logo"));
        css.Should().NotContain(".top img");
        css.Should().NotContain("border-radius").And.NotContain("box-shadow");
        script.Should().Contain("class=\"ok\"").And.Contain("class=\"ng\"").And.Contain("class=\"alert\"");
        script.Should().NotContain("badge");
        (html + script).Should().NotContain("·");
    }

    // 正式機掛在 IIS 子應用程式 /JinZhaoYi.GasQcDataLoader 下，頁面引用的靜態檔一律用相對路徑，
    // 否則 /styles.css、/app.js 會指到網站根目錄而 404。
    [Theory]
    [InlineData("/index.html")]
    [InlineData("/kanban.html")]
    public async Task Pages_reference_static_files_with_relative_paths(string page)
    {
        await using var factory = new KanbanApiFactory(new StubKanbanRepository(), apiEnabled: true);
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(page);

        Regex.Matches(html, "(?:href|src)=\"/[^/]").Should().BeEmpty();
    }

    [Fact]
    public async Task Work_page_has_kanban_tab_as_last_tab_and_mode_tabs_ignore_it()
    {
        await using var factory = new KanbanApiFactory(new StubKanbanRepository(), apiEnabled: true);
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/index.html");
        var script = await client.GetStringAsync("/app.js");
        var styles = await client.GetStringAsync("/styles.css");

        var tabs = Regex.Match(html, "<nav class=\"mode-tabs\"[^>]*>(.*?)</nav>", RegexOptions.Singleline);
        tabs.Success.Should().BeTrue();
        var buttons = Regex.Matches(tabs.Groups[1].Value, "<button[^>]*>([^<]*)</button>")
            .Select(match => match.Value)
            .ToArray();
        buttons.Should().HaveCount(3);
        buttons[^1].Should().Contain("class=\"tab-button tab-end\"")
            .And.Contain("data-href=\"kanban.html\"")
            .And.Contain(">電子看板<")
            .And.NotContain("data-mode");

        // 同一排，但推到頁籤列右端。
        Regex.IsMatch(styles, @"\.tab-button\.tab-end\s*\{\s*margin-left:\s*auto;").Should().BeTrue();

        // 模式頁籤只選有 data-mode 的按鈕，點「電子看板」不會先切換模式；跳轉在同一個視窗。
        script.Should().Contain("document.querySelectorAll(\".tab-button[data-mode]\")");
        script.Should().Contain("location.href = els.kanbanTab.dataset.href");
        script.Should().NotContain("window.open");
    }

    private static string RuleBody(string css, string selector)
    {
        var match = Regex.Match(css, $@"(?m)^{Regex.Escape(selector)}\s*\{{([^}}]*)\}}");
        match.Success.Should().BeTrue(because: $"{selector} rule should exist");
        return Regex.Replace(match.Groups[1].Value, @"\s+", " ").Trim();
    }

    private sealed class KanbanApiFactory(
        StubKanbanRepository repository,
        bool apiEnabled) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("AppLogging:File:Enabled", "false");
            builder.UseSetting("AppLogging:Seq:Enabled", "false");
            builder.UseSetting("Scheduler:DownloadApi:Enabled", apiEnabled ? "true" : "false");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IKanbanRepository>();
                services.AddSingleton<IKanbanRepository>(repository);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
            });
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class StubKanbanRepository : IKanbanRepository
    {
        public List<(DateTime Date, DateTime WindowStart)> Calls { get; } = [];

        public Task<KanbanSnapshot> GetSnapshotAsync(
            DateTime date,
            DateTime windowStart,
            CancellationToken cancellationToken)
        {
            Calls.Add((date, windowStart));
            return Task.FromResult(new KanbanSnapshot
            {
                Imports = new KanbanImportCounts { StdRows = 6, StdLots = 1, PortRows = 36, PortLots = 6 },
                PendingLots = [new KanbanPendingLot { LotNo = "25120800001", PortRowCount = 6 }],
                QcLots =
                [
                    new KanbanQcLot
                    {
                        LotNo = "25120800002",
                        Result = "Fail",
                        FailDesc = "濃度超出上下限",
                        LastExportedAt = date.AddHours(9)
                    }
                ],
                ImportErrorCount = 1,
                ImportErrors = [new KanbanImportError { ErrorType = "MfgLotNotFound", OccurrenceCount = 1 }]
            });
        }
    }
}
