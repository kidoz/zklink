using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace ZkLink.PackageValidation;

internal static class PackageCheck
{
    private const string Repository = "https://github.com/kidoz/zklink";
    private const int MaximumMemberBytes = 16 * 1024 * 1024;
    private static readonly string[] Frameworks = ["net10.0", "net11.0"];
    private static readonly JsonSerializerOptions ReportOptions = new() { WriteIndented = true };

    internal static void Run(
        string package,
        string symbols,
        string version,
        string revision,
        string report
    )
    {
        using var archive = ZipFile.OpenRead(package);
        using var symbolArchive = ZipFile.OpenRead(symbols);
        CheckEntries(
            archive,
            [
                "ZkLink.nuspec",
                "LICENSE",
                "README.md",
                "THIRD-PARTY-NOTICES.md",
                .. Assets("ZkLink", ".dll", ".xml"),
            ]
        );
        CheckEntries(symbolArchive, ["ZkLink.nuspec", .. Assets("ZkLink", ".pdb")]);
        CheckMetadata(archive, version, revision, symbols: false);
        CheckMetadata(symbolArchive, version, revision, symbols: true);
        var frameworkAssemblies = Directory
            .GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll")
            .Select(Path.GetFileNameWithoutExtension)
            .ToHashSet(StringComparer.Ordinal);
        var assemblyHashes = new JsonObject();
        var assemblyReferences = new JsonObject();
        var symbolReports = new JsonObject();
        foreach (var framework in Frameworks)
        {
            using var assembly = new MemoryStream(
                Read(archive, Asset("ZkLink", framework, ".dll")),
                writable: false
            );
            using var pe = new PEReader(assembly);
            var metadata = pe.GetMetadataReader();
            CheckAssembly(metadata, "ZkLink", framework);
            var references = metadata
                .AssemblyReferences.Select(handle =>
                    metadata.GetString(metadata.GetAssemblyReference(handle).Name)
                )
                .Order(StringComparer.Ordinal)
                .ToArray();
            Require(references.All(frameworkAssemblies.Contains));
            assemblyHashes[framework] = Convert.ToHexString(SHA256.HashData(assembly.ToArray()));
            assemblyReferences[framework] = new JsonArray(
                references.Select(value => JsonValue.Create(value)).ToArray()
            );
            symbolReports[framework] = SymbolCheck.Run(
                pe,
                Read(symbolArchive, Asset("ZkLink", framework, ".pdb")),
                revision
            );
        }

        var result = new JsonObject
        {
            ["packageId"] = "ZkLink",
            ["version"] = version,
            ["revision"] = revision,
            ["packageSha256"] = HashFile(package),
            ["symbolsSha256"] = HashFile(symbols),
            ["assets"] = new JsonArray(
                archive.Entries.Select(entry => JsonValue.Create(entry.FullName)).ToArray()
            ),
            ["packageDependencyCount"] = 0,
            ["assemblySha256"] = assemblyHashes,
            ["assemblyReferences"] = assemblyReferences,
            ["symbols"] = symbolReports,
        };
        File.WriteAllText(report, result.ToJsonString(ReportOptions) + Environment.NewLine);
    }

    internal static void Consumer(
        string assetsPath,
        string assemblyPath,
        string reportPath,
        string framework
    )
    {
        using var assets = JsonDocument.Parse(File.ReadAllBytes(assetsPath));
        using var report = JsonDocument.Parse(File.ReadAllBytes(reportPath));
        var expected = report.RootElement;
        var key = $"ZkLink/{expected.GetProperty("version").GetString()}";
        var libraries = assets.RootElement.GetProperty("libraries").EnumerateObject().ToArray();
        Require(
            libraries is [{ Name: var name, Value: var library }]
                && name == key
                && library.GetProperty("type").GetString() == "package"
        );
        Require(Frameworks.Contains(framework));
        var targets = assets.RootElement.GetProperty("targets");
        Require(targets.EnumerateObject().All(entry => Frameworks.Contains(entry.Name)));
        Require(targets.TryGetProperty(framework, out var selected));
        Require(selected.TryGetProperty(key, out var target));
        foreach (var kind in new[] { "compile", "runtime" })
        {
            var entries = target.GetProperty(kind).EnumerateObject().ToArray();
            Require(
                entries is [{ Name: var assetName }]
                    && assetName == Asset("ZkLink", framework, ".dll")
            );
        }

        Require(
            HashFile(assemblyPath)
                == expected.GetProperty("assemblySha256").GetProperty(framework).GetString()
        );
    }

    internal static void Symbols(
        string package,
        string symbols,
        string packageId,
        string revision,
        string report
    )
    {
        using var archive = ZipFile.OpenRead(package);
        using var symbolArchive = ZipFile.OpenRead(symbols);
        var result = new JsonObject();
        foreach (var framework in Frameworks)
        {
            using var assembly = new MemoryStream(
                Read(archive, Asset(packageId, framework, ".dll")),
                writable: false
            );
            using var pe = new PEReader(assembly);
            var metadata = pe.GetMetadataReader();
            CheckAssembly(metadata, packageId, framework);
            result[framework] = SymbolCheck.Run(
                pe,
                Read(symbolArchive, Asset(packageId, framework, ".pdb")),
                revision
            );
        }

        File.WriteAllText(report, result.ToJsonString(ReportOptions) + Environment.NewLine);
    }

    private static IEnumerable<string> Assets(string packageId, params string[] suffixes) =>
        Frameworks.SelectMany(framework =>
            suffixes.Select(suffix => Asset(packageId, framework, suffix))
        );

    private static string Asset(string packageId, string framework, string suffix) =>
        $"lib/{framework}/{packageId}{suffix}";

    private static void CheckAssembly(MetadataReader metadata, string packageId, string framework)
    {
        var assembly = metadata.GetAssemblyDefinition();
        Require(metadata.StringComparer.Equals(assembly.Name, packageId));
        string? targetFramework = null;
        var friends = new List<string?>();
        foreach (var handle in assembly.GetCustomAttributes())
        {
            var attribute = metadata.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference)
            {
                continue;
            }
            var parent = metadata
                .GetMemberReference((MemberReferenceHandle)attribute.Constructor)
                .Parent;
            if (parent.Kind != HandleKind.TypeReference)
            {
                continue;
            }
            var type = metadata.GetTypeReference((TypeReferenceHandle)parent);
            if (
                metadata.StringComparer.Equals(type.Namespace, "System.Runtime.Versioning")
                && metadata.StringComparer.Equals(type.Name, "TargetFrameworkAttribute")
            )
            {
                var blob = metadata.GetBlobReader(attribute.Value);
                Require(targetFramework is null && blob.ReadUInt16() == 1);
                targetFramework = blob.ReadSerializedString();
                Require(targetFramework is not null);
            }
            if (
                metadata.StringComparer.Equals(type.Namespace, "System.Runtime.CompilerServices")
                && metadata.StringComparer.Equals(type.Name, "InternalsVisibleToAttribute")
            )
            {
                var blob = metadata.GetBlobReader(attribute.Value);
                Require(blob.ReadUInt16() == 1);
                friends.Add(blob.ReadSerializedString());
            }
        }
        Require(targetFramework == $".NETCoreApp,Version=v{framework[3..]}");
        Require(
            packageId == "ZkLink"
                ? friends is ["ZkLink.Extensions.DependencyInjection"]
                : friends.Count == 0
        );
        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);
            var typeName = metadata.GetString(type.Name);
            foreach (var method in type.GetMethods())
            {
                var name = metadata.GetString(metadata.GetMethodDefinition(method).Name);
                Require(
                    (typeName, name)
                        is not
                            ("ZooKeeperTelemetry", "FlushAsync")
                            and not
                            ("RequestScheduler", "SetNextXidForTesting")
                );
            }
        }
    }

    internal static void Require(bool condition)
    {
        if (!condition)
        {
            throw new InvalidDataException("Package contract was not satisfied.");
        }
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void CheckEntries(ZipArchive archive, string[] assets)
    {
        var expected = assets
            .Concat([
                "_rels/.rels",
                "[Content_Types].xml",
                "package/services/metadata/core-properties/nuget.psmdcp",
            ])
            .ToHashSet(StringComparer.Ordinal);
        Require(archive.Entries.Count == expected.Count);
        foreach (var entry in archive.Entries)
        {
            Require(expected.Remove(entry.FullName));
            Require(entry.Length is > 0 and <= MaximumMemberBytes);
        }

        Require(expected.Count == 0);
    }

    private static void CheckMetadata(
        ZipArchive archive,
        string version,
        string revision,
        bool symbols
    )
    {
        using var content = new MemoryStream(Read(archive, "ZkLink.nuspec"), writable: false);
        var root = XElement.Load(content);
        XNamespace ns = root.Name.Namespace;
        var metadata = root.Element(ns + "metadata") ?? throw new InvalidDataException();
        Require(metadata.Element(ns + "id")?.Value == "ZkLink");
        Require(metadata.Element(ns + "version")?.Value == version);
        Require(metadata.Element(ns + "projectUrl")?.Value == Repository);
        var repository = metadata.Element(ns + "repository");
        Require(
            repository?.Attribute("type")?.Value == "git"
                && repository.Attribute("url")?.Value == Repository
                && repository.Attribute("commit")?.Value == revision
        );
        var dependencies = metadata.Element(ns + "dependencies");
        Require(dependencies is not null && !dependencies.Descendants(ns + "dependency").Any());
        Require(
            dependencies!
                .Elements(ns + "group")
                .Select(group => group.Attribute("targetFramework")?.Value)
                .ToHashSet(StringComparer.Ordinal)
                .SetEquals(Frameworks)
        );
        if (symbols)
        {
            Require(
                metadata
                    .Element(ns + "packageTypes")
                    ?.Element(ns + "packageType")
                    ?.Attribute("name")
                    ?.Value == "SymbolsPackage"
            );
        }
        else
        {
            Require(metadata.Element(ns + "authors")?.Value == "Aleksandr Pavlov");
            Require(
                metadata.Element(ns + "license")?.Value == "MIT"
                    && metadata.Element(ns + "license")?.Attribute("type")?.Value == "expression"
            );
            Require(metadata.Element(ns + "readme")?.Value == "README.md");
            foreach (var framework in Frameworks)
            {
                using var xml = new MemoryStream(
                    Read(archive, Asset("ZkLink", framework, ".xml")),
                    writable: false
                );
                var documentation = XElement.Load(xml);
                Require(
                    documentation.Element("assembly")?.Element("name")?.Value == "ZkLink"
                        && documentation.Element("members")?.Elements().Any() == true
                );
            }
        }
    }

    private static byte[] Read(ZipArchive archive, string name)
    {
        Require(archive.GetEntry(name) is not null);
        using var input = archive.GetEntry(name)!.Open();
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }
}
