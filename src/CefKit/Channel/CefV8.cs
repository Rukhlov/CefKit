using System.Runtime.InteropServices;
using CefKit.Interop;
using CefKit.Native;

namespace CefKit.Channel;

/// <summary>
/// A V8 context (cef_v8_context_t): the global scope of a document in one world. Used on the render thread only,
/// and only until OnContextReleased.
/// </summary>
internal sealed unsafe class CefV8Context : CefObject
{
    private CefV8Context(cef_v8_context_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// The context still exists.
    /// </summary>
    public bool IsValid
    {
        get
        {
            var self = Self;
            return self->is_valid(self) != 0;
        }
    }

    private cef_v8_context_t* Self => (cef_v8_context_t*)NativePtr;

    /// <summary>
    /// The context of the JavaScript that is running, or null outside of JavaScript.
    /// </summary>
    public static CefV8Context? GetCurrent() => From(Methods.cef_v8_context_get_current_context());

    /// <summary>
    /// The frame of the context.
    /// </summary>
    public CefFrame? GetFrame()
    {
        var self = Self;
        return CefFrame.From(self->get_frame(self));
    }

    /// <summary>
    /// The global object (window).
    /// </summary>
    public CefV8Value? GetGlobal()
    {
        var self = Self;
        return CefV8Value.From(self->get_global(self));
    }

    /// <summary>
    /// Both wrap the same context.
    /// </summary>
    public bool IsSame(CefV8Context other)
    {
        var self = Self;

        // CEF takes ownership of the reference to the other context
        return self->is_same(self, (cef_v8_context_t*)other.AddRefNative()) != 0;
    }

    internal static CefV8Context? From(cef_v8_context_t* ptr) => ptr == null ? null : new CefV8Context(ptr);
}

/// <summary>
/// A V8 value (cef_v8_value_t). Used on the render thread only.
/// </summary>
internal sealed unsafe class CefV8Value : CefObject
{
    private CefV8Value(cef_v8_value_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// The value is a string.
    /// </summary>
    public bool IsString
    {
        get
        {
            var self = Self;
            return self->is_string(self) != 0;
        }
    }

    private cef_v8_value_t* Self => (cef_v8_value_t*)NativePtr;

    /// <summary>
    /// A new string value.
    /// </summary>
    public static CefV8Value CreateString(string value)
    {
        fixed (char* chars = value)
        {
            var native = CefStrings.View(chars, value);
            return From(Methods.cef_v8_value_create_string(&native))
                ?? throw new InvalidOperationException("cef_v8_value_create_string returned null: not on the render thread");
        }
    }

    /// <summary>
    /// A new function that calls a handler. Only within a render process handler or V8 handler callback, or in an
    /// entered context.
    /// </summary>
    public static CefV8Value CreateFunction(string name, CefV8Handler handler)
    {
        fixed (char* chars = name)
        {
            var native = CefStrings.View(chars, name);

            // CEF takes ownership of the reference to the handler
            return From(Methods.cef_v8_value_create_function(&native, (cef_v8_handler_t*)handler.AddRefNative()))
                ?? throw new InvalidOperationException("cef_v8_value_create_function returned null: no context entered");
        }
    }

    /// <summary>
    /// The string of a string value.
    /// </summary>
    public string GetStringValue()
    {
        var self = Self;
        return CefStrings.ReadUserFree(self->get_string_value(self)) ?? string.Empty;
    }

    /// <summary>
    /// Sets a property of an object value. Returns false when V8 refused (an exception is then pending in V8).
    /// </summary>
    public bool SetValue(string key, CefV8Value value, bool readOnly)
    {
        var self = Self;
        fixed (char* chars = key)
        {
            var native = CefStrings.View(chars, key);
            var attribute = readOnly ? cef_v8_propertyattribute_t.V8_PROPERTY_ATTRIBUTE_READONLY : cef_v8_propertyattribute_t.V8_PROPERTY_ATTRIBUTE_NONE;

            // CEF takes ownership of the reference to the value
            return self->set_value_bykey(self, &native, (cef_v8_value_t*)value.AddRefNative(), attribute) != 0;
        }
    }

    internal static CefV8Value? From(cef_v8_value_t* ptr) => ptr == null ? null : new CefV8Value(ptr);
}

/// <summary>
/// A JavaScript function implemented in .NET (cef_v8_handler_t). Called on the render thread.
/// </summary>
internal abstract unsafe class CefV8Handler : CefHandler<cef_v8_handler_t>
{
    /// <summary>
    /// The function was called. Return true when handled: then result is its return value (null for undefined)
    /// and a non-null exception is thrown in JavaScript instead. The values are valid during the call only.
    /// </summary>
    protected abstract bool Execute(string name, CefV8Value? receiver, ReadOnlySpan<CefV8Value?> arguments, out CefV8Value? result,
        out string? exception);

    private protected override void Fill(cef_v8_handler_t* native) => native->execute = &ExecuteCallback;

    [UnmanagedCallersOnly]
    private static int ExecuteCallback(cef_v8_handler_t* self, cef_string_utf16_t* name, cef_v8_value_t* receiver, nuint argumentsCount,
        cef_v8_value_t** arguments, cef_v8_value_t** retval, cef_string_utf16_t* exception)
    {
        // Every value comes with a reference of its own, the one in *retval included (libcef_dll/cpptoc/v8_handler_cpptoc.cc):
        // all are wrapped first, so that all of them are released
        CefV8Value?[] values = [];
        CefV8Value? receiverValue = null;
        CefV8Value? previous = null;
        try
        {
            receiverValue = CefV8Value.From(receiver);
            previous = CefV8Value.From(*retval);
            values = new CefV8Value?[checked((int)argumentsCount)];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = CefV8Value.From(arguments[i]);
            }

            var handled = FromNative<CefV8Handler>(self).Execute(CefStrings.Read(name) ?? string.Empty, receiverValue, values,
                out var result, out var error);
            if (result is not null)
            {
                // CEF takes ownership of a new reference
                *retval = (cef_v8_value_t*)result.AddRefNative();
                result.Dispose();
            }

            if (error is not null)
            {
                CefStrings.Set(exception, error);
            }

            return handled ? 1 : 0;
        }
        catch (Exception ex)
        {
            CefRuntime.ReportCallbackException(ex);
            return 0;
        }
        finally
        {
            receiverValue?.Dispose();
            previous?.Dispose();
            foreach (var value in values)
            {
                value?.Dispose();
            }
        }
    }
}
