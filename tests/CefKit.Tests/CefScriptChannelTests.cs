using System.Runtime.InteropServices;
using System.Text.Json;
using CefKit.Channel;
using CefKit.Interop;
using Xunit;

namespace CefKit.Tests;

/// <summary>
/// The browser side of the JavaScript channel without libcef: the calls that wait for a render process, the checks of
/// JSON and of origins, the answer to a query, and the references that OnBeforePopup gets.
/// </summary>
public class CefScriptChannelTests
{
    [Fact]
    public async Task AnswersEndEvaluations()
    {
        var (json, jsonTask) = ChannelCalls.StartEvaluation("frame-answers", default);
        var (undefined, undefinedTask) = ChannelCalls.StartEvaluation("frame-answers", default);
        var (thrown, thrownTask) = ChannelCalls.StartEvaluation("frame-answers", default);
        var (gone, goneTask) = ChannelCalls.StartEvaluation("frame-answers", default);
        ChannelCalls.Complete(json, ChannelProtocol.ResultJson, "{\"a\":[1,2]}");
        ChannelCalls.Complete(undefined, ChannelProtocol.ResultUndefined, string.Empty);
        ChannelCalls.Complete(thrown, ChannelProtocol.ResultScriptError, "Uncaught Error: boom");
        ChannelCalls.Complete(gone, ChannelProtocol.ResultNoChannel, "The document went away");

        Assert.Equal("{\"a\":[1,2]}", (await jsonTask).GetRawText());
        Assert.Equal(JsonValueKind.Undefined, (await undefinedTask).ValueKind);
        Assert.Equal("Uncaught Error: boom", (await Assert.ThrowsAsync<CefScriptException>(() => thrownTask)).Message);
        Assert.Equal("The document went away", (await Assert.ThrowsAsync<CefScriptChannelException>(() => goneTask)).Message);
    }

    [Fact]
    public async Task AnAnswerThatIsNotJsonFailsTheEvaluation()
    {
        var (id, task) = ChannelCalls.StartEvaluation("frame-bad-json", default);
        ChannelCalls.Complete(id, ChannelProtocol.ResultJson, "{");
        await Assert.ThrowsAsync<CefScriptChannelException>(() => task);
    }

    [Fact]
    public async Task APongEndsAPing()
    {
        var (id, task) = ChannelCalls.StartPing("frame-ping", default);
        Assert.False(task.IsCompleted);
        ChannelCalls.Complete(id, ChannelProtocol.ResultUndefined, string.Empty);
        await task;
    }

    [Fact]
    public async Task ADetachedFrameFailsOnlyItsCalls()
    {
        var (_, evaluation) = ChannelCalls.StartEvaluation("frame-detached", default);
        var (_, ping) = ChannelCalls.StartPing("frame-detached", default);
        var (other, otherTask) = ChannelCalls.StartEvaluation("frame-staying", default);
        ChannelCalls.FailFrame("frame-detached");

        await Assert.ThrowsAsync<CefScriptChannelException>(() => evaluation);
        await Assert.ThrowsAsync<CefScriptChannelException>(() => ping);
        Assert.False(otherTask.IsCompleted);
        ChannelCalls.Complete(other, ChannelProtocol.ResultJson, "1");
        Assert.Equal(1, (await otherTask).GetInt32());
    }

    [Fact]
    public async Task ACancellationEndsTheWaitAndALateAnswerIsIgnored()
    {
        using var cancellation = new CancellationTokenSource();
        var (id, task) = ChannelCalls.StartEvaluation("frame-canceled", cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);

        ChannelCalls.Complete(id, ChannelProtocol.ResultJson, "1");
        Assert.True(task.IsCanceled);
    }

    [Fact]
    public void ACanceledTokenStartsNoCall() =>
        Assert.Throws<OperationCanceledException>(() => ChannelCalls.StartEvaluation("frame-not-started", new CancellationToken(canceled: true)));

    [Fact]
    public async Task TheFrameHandlerFailsTheCallsOfADetachedFrame()
    {
        using var browser = new FakeCefObject<cef_browser_t>();
        using var frame = new FakeCefObject<cef_frame_t>();
        var (_, task) = ChannelCalls.StartEvaluation(string.Empty, default);
        DetachFrame(browser, frame);

        await Assert.ThrowsAsync<CefScriptChannelException>(() => task);
        Assert.Equal(1, frame.Releases);
        Assert.Equal(1, browser.Releases);
    }

    [Theory]
    [InlineData("{\"a\":1}")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    [InlineData("null")]
    public void JsonPasses(string json) => CefScriptChannel.CheckJson(json, "json");

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{'a':1}")]
    [InlineData("[1,]")]
    public void TextThatIsNotJsonThrows(string text) => Assert.Throws<ArgumentException>(() => CefScriptChannel.CheckJson(text, "json"));

    [Theory]
    [InlineData("https://Example.COM/", "https://example.com")]
    [InlineData("http://localhost:8080/path", "http://localhost:8080")]
    [InlineData("https://example.com:443", "https://example.com")]
    [InlineData("https://例え.jp", "https://xn--r8jz45g.jp")]
    [InlineData("http://[::1]:5000", "http://[::1]:5000")]
    public void OriginsReadAsLocationOrigin(string origin, string expected) => Assert.Equal(expected, CefScriptChannel.NormalizeOrigin(origin));

    [Theory]
    [InlineData("example.com")]
    [InlineData("data:text/html,x")]
    [InlineData("")]
    public void WhatIsNotAnOriginThrows(string origin) => Assert.Throws<ArgumentException>(() => CefScriptChannel.NormalizeOrigin(origin));

    [Fact]
    public unsafe void AQueryIsAnsweredOnce()
    {
        // A frame that went away: the answer is dropped, the frame reference released
        using var frame = new FakeCefObject<cef_frame_t>();
        frame.Ptr->is_valid = &Invalid;
        var callback = new CefScriptQueryCallback(new CefFrame(frame.Ptr), contextId: 1, queryId: 2);

        Assert.Throws<ArgumentException>(() => callback.Success("{"));
        Assert.Equal(0, frame.Releases);
        callback.Success("1");
        callback.Success("2");
        callback.Failure("too late");
        Assert.Equal(1, frame.Releases);
    }

    [Fact]
    public unsafe void OnBeforePopupReleasesTheReferencesItGets()
    {
        // CEF passes the opener's client and an extra_info with references of their own; CefKit used to keep the
        // client's, so a closed browser never let its client go
        var client = new CefClient();
        var clientStruct = (cef_client_t*)client.AddRefNative();
        clientStruct->@base.add_ref(&clientStruct->@base);
        using var browser = new FakeCefObject<cef_browser_t>();
        using var frame = new FakeCefObject<cef_frame_t>();
        using var extraInfo = new FakeCefObject<cef_dictionary_value_t>();
        var handler = new RefusingLifeSpanHandler();
        var native = (cef_life_span_handler_t*)handler.AddRefNative();
        var clientArgument = clientStruct;
        var extraInfoArgument = extraInfo.Ptr;
        var empty = default(cef_string_utf16_t);
        var noJavascriptAccess = 0;

        var cancel = native->on_before_popup(native, browser.Ptr, frame.Ptr, 1, &empty, &empty, cef_window_open_disposition_t.CEF_WOD_NEW_FOREGROUND_TAB,
            1, null, null, &clientArgument, null, &extraInfoArgument, &noJavascriptAccess);

        Assert.Equal(1, cancel);
        Assert.Equal(1, handler.Popups);
        Assert.Equal(1, client.NativeRefCount);
        Assert.Equal(1, extraInfo.Releases);
        Assert.True(clientArgument == clientStruct && extraInfoArgument == extraInfo.Ptr);
        clientStruct->@base.release(&clientStruct->@base);
        native->@base.release(&native->@base);
    }

    /// <summary>
    /// CEF reports a detached frame, whose identifier reads as empty: no string from CEF to free.
    /// </summary>
    private static unsafe void DetachFrame(FakeCefObject<cef_browser_t> browser, FakeCefObject<cef_frame_t> frame)
    {
        frame.Ptr->get_identifier = &NoIdentifier;
        var handler = (cef_frame_handler_t*)ChannelFrameHandler.Instance.AddRefNative();
        handler->on_frame_detached(handler, browser.Ptr, frame.Ptr);
        handler->@base.release(&handler->@base);
    }

    [UnmanagedCallersOnly]
    private static unsafe int Invalid(cef_frame_t* self) => 0;

    [UnmanagedCallersOnly]
    private static unsafe cef_string_utf16_t* NoIdentifier(cef_frame_t* self) => null;

    private sealed class RefusingLifeSpanHandler : CefLifeSpanHandler
    {
        public int Popups { get; private set; }

        protected override bool OnBeforePopup(CefBrowser browser, CefFrame frame, string targetUrl, string targetFrameName, bool userGesture)
        {
            Popups++;
            return true;
        }
    }
}
