using CefKit.Interop;

namespace CefKit.Channel;

/// <summary>
/// The JavaScript channel between its browser side (<see cref="CefScriptChannel"/>) and its render process side
/// (<see cref="RenderProcessSide"/>): the settings in extra_info, the process messages, and the JavaScript layer
/// that the browser side sends with the settings, so that a fix of the layer needs no new runtime.
/// </summary>
internal static class ChannelProtocol
{
    /// <summary>
    /// Version of the protocol: a render process of another CefKit release reports its own in <see cref="Ready"/>.
    /// </summary>
    public const int Version = 1;

    public const string VersionKey = "cefkit.channel.version";

    public const string LayerKey = "cefkit.channel.layer";

    public const string DocumentScriptKey = "cefkit.channel.document-script";

    public const string GlobalNameKey = "cefkit.channel.global-name";

    /// <summary>
    /// The allowed origins, one per line; empty for any origin.
    /// </summary>
    public const string AllowedOriginsKey = "cefkit.channel.allowed-origins";

    public const string SubframesKey = "cefkit.channel.subframes";

    /// <summary>
    /// Browser to render: request id, script.
    /// </summary>
    public const string Evaluate = "cefkit.eval";

    /// <summary>
    /// Browser to render: JSON for channel.onmessage. Render to browser: context id, JSON of channel.post.
    /// </summary>
    public const string Post = "cefkit.post";

    /// <summary>
    /// Browser to render: context id, query id, 1 for an answer (then JSON, empty for undefined) or 0 for a failure
    /// (then its message).
    /// </summary>
    public const string Answer = "cefkit.answer";

    /// <summary>
    /// Browser to render: request id; answered with <see cref="Pong"/> without V8.
    /// </summary>
    public const string Ping = "cefkit.ping";

    /// <summary>
    /// Render to browser: protocol version, context id, 1 when the page has the channel (its origin is allowed).
    /// </summary>
    public const string Ready = "cefkit.ready";

    /// <summary>
    /// Render to browser: request id, one of the Result* statuses, JSON or the text of an error.
    /// </summary>
    public const string Result = "cefkit.result";

    /// <summary>
    /// Render to browser: context id, query id, JSON of channel.query.
    /// </summary>
    public const string Query = "cefkit.query";

    /// <summary>
    /// Render to browser: request id of a <see cref="Ping"/>.
    /// </summary>
    public const string Pong = "cefkit.pong";

    /// <summary>
    /// Render to browser: context id, text of an exception of the document script or of the layer.
    /// </summary>
    public const string Error = "cefkit.error";

    public const int ResultJson = 0;

    public const int ResultUndefined = 1;

    public const int ResultScriptError = 2;

    public const int ResultNoChannel = 3;

    /// <summary>
    /// Script URLs in stack traces and DevTools.
    /// </summary>
    public const string LayerUrl = "cefkit://channel/layer.js";

    public const string DocumentScriptUrl = "cefkit://channel/document-script.js";

    public const string EvaluateUrl = "cefkit://channel/evaluate.js";

    /// <summary>
    /// The layer: evaluated in a new main world context, it is a function that the render process side calls once
    /// with its native function, the allowed origins, the global name (or null) and the compiled document script (or
    /// null). It takes what it uses before the page's scripts run, reports through native('ready', page), gives the
    /// page its channel when the origin is allowed, and returns the dispatcher for the render process side:
    /// dispatch('result', requestId, value), dispatch('message', json), dispatch('answer', queryId, ok, text).
    /// </summary>
    public const string Layer = """
        (function (native, allowedOrigins, globalName, documentScript) {
          'use strict';
          const stringify = JSON.stringify;
          const parse = JSON.parse;
          const apply = Reflect.apply;
          const then = Promise.prototype.then;
          const resolve = Promise.resolve.bind(Promise);
          const PromiseConstructor = Promise;
          const ErrorConstructor = Error;
          const toText = String;
          const report = typeof reportError === 'function' ? reportError : null;
          const queries = Object.create(null);
          let lastQuery = 0;
          let handler = null;

          function toJson(value) {
            const json = stringify(value);
            return json === undefined ? 'null' : json;
          }

          function describe(error) {
            try {
              return toText(error);
            } catch (e) {
              return 'Error';
            }
          }

          function reply(id, value) {
            let json;
            try {
              json = stringify(value);
            } catch (e) {
              native('result', id, 2, describe(e));
              return;
            }
            if (json === undefined) {
              native('result', id, 1, '');
            } else {
              native('result', id, 0, json);
            }
          }

          function settle(id, value) {
            try {
              if (value !== null && (typeof value === 'object' || typeof value === 'function') && typeof value.then === 'function') {
                apply(then, resolve(value), [v => reply(id, v), e => native('result', id, 2, describe(e))]);
                return;
              }
            } catch (e) {
              native('result', id, 2, describe(e));
              return;
            }
            reply(id, value);
          }

          const channel = Object.freeze({
            post(value) {
              native('post', toJson(value));
            },
            query(value) {
              const json = toJson(value);
              return new PromiseConstructor((ok, fail) => {
                const id = ++lastQuery;
                queries[id] = [ok, fail];
                native('query', id, json);
              });
            },
            get onmessage() {
              return handler;
            },
            set onmessage(value) {
              handler = typeof value === 'function' ? value : null;
            },
          });

          function dispatch(kind, a, b, c) {
            if (kind === 'result') {
              settle(a, b);
            } else if (kind === 'message') {
              const current = handler;
              if (current !== null) {
                try {
                  current(parse(a));
                } catch (e) {
                  if (report !== null) {
                    report(e);
                  }
                }
              }
            } else if (kind === 'answer') {
              const query = queries[a];
              if (query !== undefined) {
                delete queries[a];
                if (!b) {
                  query[1](new ErrorConstructor(c));
                  return;
                }
                let value;
                try {
                  value = c === '' ? undefined : parse(c);
                } catch (e) {
                  query[1](e);
                  return;
                }
                query[0](value);
              }
            }
          }

          const origin = location.origin;
          const origins = allowedOrigins === '' ? [] : allowedOrigins.split('\n');
          const page = origins.length === 0 || (origin !== 'null' && origins.indexOf(origin) >= 0);
          native('ready', page);
          if (page) {
            if (globalName !== null) {
              Object.defineProperty(globalThis, globalName, { value: channel, enumerable: false, writable: false, configurable: false });
            }
            if (documentScript !== null) {
              try {
                documentScript(channel);
              } catch (e) {
                native('error', describe(e));
              }
            }
          }
          return dispatch;
        })
        """;

    /// <summary>
    /// Sends a message to the process at the other end of a frame; arguments are integers or strings.
    /// </summary>
    public static void Send(CefFrame frame, cef_process_id_t target, string name, params ReadOnlySpan<object> arguments)
    {
        using var message = CefProcessMessage.Create(name);
        using (var list = message.GetArgumentList())
        {
            for (var i = 0; i < arguments.Length; i++)
            {
                switch (arguments[i])
                {
                    case int value:
                        list.SetInt(i, value);
                        break;
                    case string value:
                        list.SetString(i, value);
                        break;
                    default:
                        throw new ArgumentException($"Argument {i} of {name} is neither an integer nor a string", nameof(arguments));
                }
            }
        }

        frame.SendProcessMessage(target, message);
    }
}
