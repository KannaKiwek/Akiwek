using System.Text.Json.Serialization;

namespace Skua.Core.Models;

public sealed class VaultItemEntry
{
    [JsonPropertyName("ID")]
    public int ID { get; set; }

    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("Quantity")]
    public int Quantity { get; set; }

    [JsonPropertyName("MaxStack")]
    public int MaxStack { get; set; }

    [JsonPropertyName("Location")]
    public string Location { get; set; } = "Bag";

    [JsonPropertyName("Coins")]
    public bool Coins { get; set; }

    [JsonPropertyName("Upgrade")]
    public bool Upgrade { get; set; }

    [JsonPropertyName("Category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("Equipped")]
    public bool Equipped { get; set; }
}

public sealed class AccountVaultSnapshot
{
    [JsonPropertyName("Username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("Server")]
    public string Server { get; set; } = string.Empty;

    [JsonPropertyName("LastUpdatedUtc")]
    public DateTime LastUpdatedUtc { get; set; }

    [JsonPropertyName("Level")]
    public int Level { get; set; }

    [JsonPropertyName("Gold")]
    public int Gold { get; set; }

    [JsonPropertyName("Coins")]
    public int Coins { get; set; }

    [JsonPropertyName("CurrentClass")]
    public string CurrentClass { get; set; } = string.Empty;

    [JsonPropertyName("CurrentClassRank")]
    public int CurrentClassRank { get; set; }

    [JsonPropertyName("InventorySpace")]
    public int InventorySpace { get; set; }

    [JsonPropertyName("InventoryUsed")]
    public int InventoryUsed { get; set; }

    [JsonPropertyName("BankCount")]
    public int BankCount { get; set; }

    [JsonPropertyName("IsMember")]
    public bool IsMember { get; set; }

    [JsonPropertyName("Items")]
    public List<VaultItemEntry> Items { get; set; } = new();
}
