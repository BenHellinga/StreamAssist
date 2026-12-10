using System.ComponentModel;
using System.Globalization;

namespace StreamAssist.Scripting.Runtime;



/// <summary>
/// Reads a parameter as its kind for a script's <c>P</c> (the file the app writes next to it); scripts never use it.
/// Text that isn't missing is read as it is, a missing one is ""; a number, true / false or character that's missing or
/// can't be read is an error naming the parameter.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ParameterReader
{
    public static string Text(IParameters parameters, string name) => parameters.Get(name);



    public static int Int(IParameters parameters, string name) =>
        int.TryParse(Value(parameters, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : throw Wrong(parameters, name, "a whole number");



    public static double Double(IParameters parameters, string name) =>
        double.TryParse(Value(parameters, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : throw Wrong(parameters, name, "a number");



    public static bool Bool(IParameters parameters, string name) =>
        bool.TryParse(Value(parameters, name), out var value) ? value : throw Wrong(parameters, name, "true or false");



    public static char Char(IParameters parameters, string name) =>
        Value(parameters, name) is { Length: 1 } text ? text[0] : throw Wrong(parameters, name, "one character");



    // helpers



    private static string Value(IParameters parameters, string name) => parameters.Get(name).Trim();



    private static StreamAssistException Wrong(IParameters parameters, string name, string kind) => parameters.Contains(name)
        ? new($"parameter '{name}' isn't {kind} ('{parameters.Get(name)}')")
        : new($"no parameter '{name}'");
}
