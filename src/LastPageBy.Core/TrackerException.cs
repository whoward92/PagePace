namespace LastPageBy.Core;

/// <summary>A rule was broken in a way the reader can fix. The message is shown to them as is.</summary>
public sealed class TrackerException(string message) : Exception(message);
