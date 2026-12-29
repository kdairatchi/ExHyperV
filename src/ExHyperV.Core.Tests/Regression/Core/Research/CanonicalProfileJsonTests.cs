using System.Text;
using System.Text.Json.Nodes;
using ExHyperV.Research;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// Canonical JSON is the contract <c>resolvedProfileSha256</c> hinges on:
/// same tree in → same bytes out → same hash. These tests guard the
/// property order + whitespace discipline.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class CanonicalProfileJsonTests
{
    [TestMethod]
    public void Serialize_SortsObjectPropertiesWithOrdinalComparer()
    {
        JsonObject obj = new()
        {
            ["zebra"] = 1,
            ["apple"] = 2,
            ["Mango"] = 3,
        };

        string json = Encoding.UTF8.GetString(CanonicalProfileJson.Serialize(obj));

        Assert.AreEqual(
            "{\"Mango\":3,\"apple\":2,\"zebra\":1}",
            json,
            "Ordinal sort puts uppercase before lowercase and is locale-independent.");
    }

    [TestMethod]
    public void Serialize_PreservesArrayOrder()
    {
        JsonArray arr = [3, 1, 2];

        string json = Encoding.UTF8.GetString(CanonicalProfileJson.Serialize(arr));

        Assert.AreEqual("[3,1,2]", json,
            "Array order carries meaning in a profile (step sequence) — must not be sorted.");
    }

    [TestMethod]
    public void Serialize_SameLogicalTree_ProducesByteIdenticalOutput()
    {
        JsonObject left = new() { ["b"] = 1, ["a"] = 2 };
        JsonObject right = new() { ["a"] = 2, ["b"] = 1 };

        byte[] leftBytes = CanonicalProfileJson.Serialize(left);
        byte[] rightBytes = CanonicalProfileJson.Serialize(right);

        CollectionAssert.AreEqual(leftBytes, rightBytes);
    }

    [TestMethod]
    public void Serialize_RecursesIntoNestedObjects()
    {
        JsonObject obj = new()
        {
            ["outer"] = new JsonObject { ["z"] = 1, ["a"] = 2 },
            ["aaa"] = 0,
        };

        string json = Encoding.UTF8.GetString(CanonicalProfileJson.Serialize(obj));

        Assert.AreEqual("{\"aaa\":0,\"outer\":{\"a\":2,\"z\":1}}", json);
    }

    [TestMethod]
    public void Serialize_HandlesNull()
    {
        string json = Encoding.UTF8.GetString(CanonicalProfileJson.Serialize(null));

        Assert.AreEqual("null", json);
    }

    [TestMethod]
    public void Serialize_IsUtf8WithoutBom()
    {
        byte[] bytes = CanonicalProfileJson.Serialize(new JsonObject { ["x"] = 1 });

        Assert.AreNotEqual((byte)0xEF, bytes[0],
            "Canonical bytes must not carry a UTF-8 BOM — stable across tools that compute sha256 on the raw stream.");
    }
}
