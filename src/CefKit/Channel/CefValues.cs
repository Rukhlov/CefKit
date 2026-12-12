using CefKit.Interop;
using CefKit.Native;

namespace CefKit.Channel;

/// <summary>
/// A message between the browser process and a render process (cef_process_message_t). Sending it moves its
/// contents: the message is invalid afterwards.
/// </summary>
internal sealed unsafe class CefProcessMessage : CefObject
{
    private CefProcessMessage(cef_process_message_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// Name of the message.
    /// </summary>
    public string Name
    {
        get
        {
            var self = Self;
            return CefStrings.ReadUserFree(self->get_name(self)) ?? string.Empty;
        }
    }

    private cef_process_message_t* Self => (cef_process_message_t*)NativePtr;

    /// <summary>
    /// A new message with an empty argument list.
    /// </summary>
    public static CefProcessMessage Create(string name)
    {
        fixed (char* chars = name)
        {
            var value = CefStrings.View(chars, name);
            return new CefProcessMessage(Methods.cef_process_message_create(&value));
        }
    }

    /// <summary>
    /// The arguments; changes go into the message.
    /// </summary>
    public CefListValue GetArgumentList()
    {
        var self = Self;
        return new CefListValue(self->get_argument_list(self));
    }

    internal static CefProcessMessage? From(cef_process_message_t* ptr) => ptr == null ? null : new CefProcessMessage(ptr);
}

/// <summary>
/// A list of values (cef_list_value_t).
/// </summary>
internal sealed unsafe class CefListValue : CefObject
{
    internal CefListValue(cef_list_value_t* ptr)
        : base(ptr)
    {
    }

    /// <summary>
    /// Number of values.
    /// </summary>
    public int Count
    {
        get
        {
            var self = Self;
            return checked((int)self->get_size(self));
        }
    }

    private cef_list_value_t* Self => (cef_list_value_t*)NativePtr;

    /// <summary>
    /// The value at an index as text: a string as it is, an integer in invariant digits, anything else empty.
    /// </summary>
    public string GetText(int index)
    {
        var self = Self;
        return self->get_type(self, (nuint)index) switch
        {
            cef_value_type_t.VTYPE_STRING => CefStrings.ReadUserFree(self->get_string(self, (nuint)index)) ?? string.Empty,
            cef_value_type_t.VTYPE_INT => self->get_int(self, (nuint)index).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => string.Empty,
        };
    }

    /// <summary>
    /// The integer at an index, 0 for another type.
    /// </summary>
    public int GetInt(int index)
    {
        var self = Self;
        return self->get_int(self, (nuint)index);
    }

    /// <summary>
    /// Sets a string at an index; the list grows as needed.
    /// </summary>
    public void SetString(int index, string value)
    {
        var self = Self;
        fixed (char* chars = value)
        {
            var native = CefStrings.View(chars, value);
            self->set_string(self, (nuint)index, &native);
        }
    }

    /// <summary>
    /// Sets an integer at an index; the list grows as needed.
    /// </summary>
    public void SetInt(int index, int value)
    {
        var self = Self;
        self->set_int(self, (nuint)index, value);
    }
}

/// <summary>
/// A dictionary of values (cef_dictionary_value_t), e.g. the extra_info of a browser.
/// </summary>
internal sealed unsafe class CefDictionaryValue : CefObject
{
    private CefDictionaryValue(cef_dictionary_value_t* ptr)
        : base(ptr)
    {
    }

    private cef_dictionary_value_t* Self => (cef_dictionary_value_t*)NativePtr;

    /// <summary>
    /// A new empty dictionary.
    /// </summary>
    public static CefDictionaryValue Create() => new(Methods.cef_dictionary_value_create());

    /// <summary>
    /// The dictionary has a value for the key.
    /// </summary>
    public bool HasKey(string key)
    {
        var self = Self;
        fixed (char* chars = key)
        {
            var native = CefStrings.View(chars, key);
            return self->has_key(self, &native) != 0;
        }
    }

    /// <summary>
    /// The integer for a key, 0 when there is none.
    /// </summary>
    public int GetInt(string key)
    {
        var self = Self;
        fixed (char* chars = key)
        {
            var native = CefStrings.View(chars, key);
            return self->get_int(self, &native);
        }
    }

    /// <summary>
    /// The boolean for a key, false when there is none.
    /// </summary>
    public bool GetBool(string key)
    {
        var self = Self;
        fixed (char* chars = key)
        {
            var native = CefStrings.View(chars, key);
            return self->get_bool(self, &native) != 0;
        }
    }

    /// <summary>
    /// The string for a key, empty when there is none.
    /// </summary>
    public string GetString(string key)
    {
        var self = Self;
        fixed (char* chars = key)
        {
            var native = CefStrings.View(chars, key);
            return CefStrings.ReadUserFree(self->get_string(self, &native)) ?? string.Empty;
        }
    }

    /// <summary>
    /// Sets a string for a key.
    /// </summary>
    public void SetString(string key, string value)
    {
        var self = Self;
        fixed (char* keyChars = key)
        fixed (char* valueChars = value)
        {
            var nativeKey = CefStrings.View(keyChars, key);
            var nativeValue = CefStrings.View(valueChars, value);
            self->set_string(self, &nativeKey, &nativeValue);
        }
    }

    /// <summary>
    /// Sets an integer for a key.
    /// </summary>
    public void SetInt(string key, int value)
    {
        var self = Self;
        fixed (char* chars = key)
        {
            var native = CefStrings.View(chars, key);
            self->set_int(self, &native, value);
        }
    }

    /// <summary>
    /// Sets a boolean for a key.
    /// </summary>
    public void SetBool(string key, bool value)
    {
        var self = Self;
        fixed (char* chars = key)
        {
            var native = CefStrings.View(chars, key);
            self->set_bool(self, &native, value ? 1 : 0);
        }
    }

    internal static CefDictionaryValue? From(cef_dictionary_value_t* ptr) => ptr == null ? null : new CefDictionaryValue(ptr);
}
