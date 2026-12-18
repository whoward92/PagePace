using SQLite;

namespace LastPageBy.Core.Models;

public sealed class Setting
{
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}
