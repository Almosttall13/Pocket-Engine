using System.Security.Cryptography;
using System.Text;
using PocketEngine.Actions;

namespace PocketEngine.App;

/// <summary>Interim canonical identity, scoped by the accompanying DecisionToken; never a save-format identity.</summary>
public static class ActionIdentity
{
    public static ActionId For(PlayerAction action) => new(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ActionJson.Serialize(action)))));
}
