using System.Net;
using LoupixDeck.Models.Layers;
using LoupixDeck.Services;
using LoupixDeck.Services.GrokBot;
using LoupixDeck.Utils;
using SkiaSharp;

namespace LoupixDeck.Macros.Tests;

public class GrokBotAndTileLayoutTests
{
    [Fact]
    public void Background_is_the_default_trigger_mode()
    {
        GrokBotRequest request = GrokBotTrigger.Parse(["Home", "", "https://example.test/hook"]);
        Assert.Equal(GrokBotTriggerMode.Background, request.Mode);
        Assert.Equal(GrokBotHttpMethod.Post, request.Method);
        Assert.True(GrokBotTrigger.TryCreateUri(request.Target, out Uri uri));
        Assert.Equal("example.test", uri.Host);
    }

    [Fact]
    public void Open_mode_is_opt_in_and_http_only()
    {
        Assert.Equal(GrokBotTriggerMode.Open, GrokBotTrigger.ParseMode("Open"));
        Assert.False(GrokBotTrigger.TryCreateUri("javascript:alert(1)", out _));
        Assert.False(GrokBotTrigger.TryCreateUri("file:///tmp/x", out _));
    }

    [Fact]
    public void Builds_a_post_with_json_headers_and_bearer_from_an_env_var()
    {
        Environment.SetEnvironmentVariable("HOMEDECK_TEST_TOKEN", "secret-token");
        try
        {
            GrokBotRequest request = GrokBotTrigger.Parse(
                ["Bot", "Background", "https://example.test/hook", "Post", "HOMEDECK_TEST_TOKEN", "X-Bot: Home", "{\"ok\":true}"]);
            using HttpRequestMessage message = GrokBotTrigger.BuildHttpRequest(request, new Uri(request.Target));

            Assert.Equal(HttpMethod.Post, message.Method);
            Assert.Equal("Bearer", message.Headers.Authorization?.Scheme);
            Assert.Equal("secret-token", message.Headers.Authorization?.Parameter);
            Assert.True(message.Headers.TryGetValues("X-Bot", out IEnumerable<string> values));
            Assert.Equal("Home", values.Single());
            Assert.Equal("application/json", message.Content?.Headers.ContentType?.MediaType);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOMEDECK_TEST_TOKEN", null);
        }
    }

    [Fact]
    public async Task Background_trigger_posts_without_throwing_on_a_local_endpoint()
    {
        var listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:18765/");
        listener.Start();
        Task<HttpListenerContext> pending = listener.GetContextAsync();
        try
        {
            GrokBotRequest request = GrokBotTrigger.Parse(
                ["Bot", "Background", "http://127.0.0.1:18765/hook", "Post", "", "", "{\"n\":1}"]);
            Task<bool> send = GrokBotTrigger.ExecuteAsync(request);
            HttpListenerContext context = await pending;
            Assert.Equal("POST", context.Request.HttpMethod);
            context.Response.StatusCode = 204;
            context.Response.Close();
            Assert.True(await send);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void Caption_reserves_a_bottom_safe_zone_and_oversized_icons_shrink()
    {
        TextLayer caption = new() { Visible = true, PositionY = 27, Text = "Mixer" };
        SKRect content = TileIconLayout.ContentRect(90, 90, [caption]);
        Assert.True(content.Bottom < 90);
        Assert.Equal(0, content.Top);

        SKRect oversized = new(0, 0, 90, 90);
        SKRect fitted = TileIconLayout.FitIntoContent(oversized, content, 90, 90);
        Assert.True(fitted.Width <= 90 * 0.70f);
        Assert.True(fitted.Bottom <= content.Bottom + 0.5f);
        Assert.True(fitted.Top >= content.Top - 0.5f);
    }

    [Fact]
    public void Contain_keeps_a_wide_glyph_inside_the_box()
    {
        SKRect box = new(0, 0, 90, 90);
        SKRect glyph = TileIconLayout.ContainGlyph(box, 100, 40);
        Assert.Equal(90, glyph.Width, 3);
        Assert.True(glyph.Height < 90);
        Assert.True(glyph.Top > 0);
    }

    [Fact]
    public void Button_dispatch_scope_round_trips_the_source_index()
    {
        using (ButtonDispatchScope.Enter(LoupixDeck.PluginSdk.ButtonTargets.TouchButton, 4))
        {
            Assert.Equal(4, ButtonDispatchScope.SourceIndex);
        }

        Assert.Null(ButtonDispatchScope.SourceIndex);
    }
}
