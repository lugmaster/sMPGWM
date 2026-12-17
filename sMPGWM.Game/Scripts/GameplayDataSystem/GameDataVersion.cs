using System;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace sMPGWM.Scripts.GameplayDataSystem;

internal static class GameDataVersion
{
    internal static void Require(JToken document)
    {
        if (document["Version"]?.Type != JTokenType.String ||
            !Regex.IsMatch((string)document["Version"]!, @"\A4\.[0-9]+\z") ||
            document["SchemaVersion"]?.Type != JTokenType.String || (string?)document["SchemaVersion"] != "4.0")
            throw new ArgumentException("Version must be 4.x and SchemaVersion must be 4.0.");
    }
}
