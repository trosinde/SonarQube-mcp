using System.Net;
using SonarMcp.Core.Instances;
using SonarMcp.Core.Sonar;

namespace SonarMcp.Tests;

public sealed class SonarWriterTests
{
    private static readonly Instance Prod = new() { Name = "PROD", Url = Fake.Url };

    /// <summary>Records method, path and form body; answers with a queue of responses or hangs (timeout).</summary>
    private sealed class PostRecorder : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, Dictionary<string, string> Form)> Requests { get; } = [];

        public Queue<(HttpStatusCode Status, string Body)> Responses { get; } = new();

        public bool Hang { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var form = body.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Split('=', 2))
                .ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p.Length > 1 ? p[1] : ""));
            Requests.Add((request.Method, request.RequestUri!.AbsolutePath.TrimStart('/'), form));
            if (Hang)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            var (status, text) = Responses.Count > 0 ? Responses.Dequeue() : (HttpStatusCode.OK, "{}");
            return new HttpResponseMessage(status) { Content = new StringContent(text) };
        }
    }

    private static SonarWriter Writer(PostRecorder handler, int timeoutSeconds = 30) =>
        new(new SonarHttp(Prod, Fake.Token, new ServerSettings { TimeoutSeconds = timeoutSeconds }, handler, (_, _) => Task.CompletedTask));

    [Fact]
    public async Task Comment_and_transition_are_form_posts()
    {
        var handler = new PostRecorder();
        var writer = Writer(handler);

        await writer.AddCommentAsync("AX1", "[AI-assisted review] internal endpoint", TestContext.Current.CancellationToken);
        await writer.DoTransitionAsync("AX1", "accept", TestContext.Current.CancellationToken);

        Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Post, r.Method));
        Assert.Equal("api/issues/add_comment", handler.Requests[0].Path);
        Assert.Equal("AX1", handler.Requests[0].Form["issue"]);
        Assert.Equal("[AI-assisted review] internal endpoint", handler.Requests[0].Form["text"]);
        Assert.Equal("api/issues/do_transition", handler.Requests[1].Path);
        Assert.Equal("accept", handler.Requests[1].Form["transition"]);
    }

    [Fact]
    public async Task Bulk_change_sends_keys_transition_comment_without_notifications()
    {
        var handler = new PostRecorder();
        handler.Responses.Enqueue((HttpStatusCode.OK, "{\"total\":3,\"success\":2,\"ignored\":1,\"failures\":0}"));
        var writer = Writer(handler);

        var result = await writer.BulkChangeAsync(["AX1", "AX2", "AX3"], "wontfix", "[AI-assisted review] ok", TestContext.Current.CancellationToken);

        var form = Assert.Single(handler.Requests).Form;
        Assert.Equal("AX1,AX2,AX3", form["issues"]);
        Assert.Equal("wontfix", form["do_transition"]);
        Assert.Equal("[AI-assisted review] ok", form["comment"]);
        Assert.Equal("false", form["sendNotifications"]);
        Assert.Equal(new BulkChangeResult(3, 2, 1, 0), result);
    }

    [Fact]
    public async Task Bulk_change_refuses_more_than_500_keys()
    {
        var writer = Writer(new PostRecorder());
        var keys = Enumerable.Range(0, 501).Select(i => "K" + i).ToList();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.BulkChangeAsync(keys, "accept", null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_timed_out_post_is_not_sent_again()
    {
        var handler = new PostRecorder { Hang = true };
        var writer = Writer(handler, timeoutSeconds: 1);

        var ex = await Assert.ThrowsAsync<SonarApiException>(() => writer.DoTransitionAsync("AX1", "accept", TestContext.Current.CancellationToken));

        Assert.Equal(SonarErrorKind.Timeout, ex.Kind);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_rate_limited_post_is_retried_once()
    {
        var handler = new PostRecorder();
        handler.Responses.Enqueue((HttpStatusCode.TooManyRequests, ""));
        handler.Responses.Enqueue((HttpStatusCode.OK, "{}"));

        await Writer(handler).AddCommentAsync("AX1", "x", TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Forbidden_names_administer_issues_and_never_the_token()
    {
        var handler = new PostRecorder();
        handler.Responses.Enqueue((HttpStatusCode.Forbidden, "{\"errors\":[{\"msg\":\"Insufficient privileges\"}]}"));

        var ex = await Assert.ThrowsAsync<SonarApiException>(() => Writer(handler).DoTransitionAsync("AX1", "accept", TestContext.Current.CancellationToken));

        Assert.Equal(SonarErrorKind.Forbidden, ex.Kind);
        Assert.Contains("Administer Issues", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Fake.Token, ex.Message, StringComparison.Ordinal);
    }
}
