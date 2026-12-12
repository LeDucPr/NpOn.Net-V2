using System.Diagnostics;
using System.Reflection;
using System.ServiceModel;
using System.Text.RegularExpressions;
using Common.Extensions.NpOn.CommonEnums.AppConfigEnums;
using Common.Extensions.NpOn.CommonMode;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ProtoBuf.Grpc.Reflection;

namespace Common.Applications.ApplicationsExtensions.NpOn.AddGrpcAppExtUse;

/// <summary>
/// Exports Code-First protobuf-net.Grpc contracts as .proto schema files during development.
/// </summary>
public static class AutoGenerateGrpcProtoExtensions
{
    public static void ExportProtoFileOnDev(this IApplicationBuilder app, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(assembly);

        if (!EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool())
            return;

        var logger = ResolveLogger(app);
        string currentDir = Directory.GetCurrentDirectory();
        string protoRootPath = Path.Combine(currentDir, "proto");

        try
        {
            if (Directory.Exists(protoRootPath))
                Directory.Delete(protoRootPath, true);

            Directory.CreateDirectory(protoRootPath);

            var generator = new SchemaGenerator();
            string bclDirectory = Path.Combine(protoRootPath, "protobuf-net");
            if (!Directory.Exists(bclDirectory))
                Directory.CreateDirectory(bclDirectory);

            const string bclContent = @"syntax = ""proto3"";
                package bcl;

                message TimeSpan {
                   int64 value = 1;
                   int32 scale = 2;
                }
                message DateTime {
                   int64 value = 1;
                   int32 scale = 2;
                   int32 kind = 3;
                }
                message NetObjectProxy {
                   int32 existingObjectKey = 1;
                   int32 newObjectKey = 2;
                   int32 existingTypeKey = 3;
                   int32 newTypeKey = 4;
                   int32 typeNameKey = 5;
                   bytes payload = 8;
                   string typeString = 9;
                }
                message Guid {
                   fixed64 lo = 1;
                   fixed64 hi = 2;
                }
                message Decimal {
                   uint64 lo = 1;
                   uint32 hi = 2;
                   uint32 signScale = 3;
                }";
            File.WriteAllText(Path.Combine(bclDirectory, "bcl.proto"), bclContent);

            var contractTypes = DiscoverServiceContracts(assembly);

            foreach (Type type in contractTypes)
            {
                string schema = generator.GetSchema(type);
                string nameSpace = type.Namespace ?? string.Empty;
                string subFolder = string.Empty;

                string[] segments = nameSpace.Split('.');
                for (int i = segments.Length - 1; i >= 0; i--)
                {
                    if (segments[i].Contains("Controllers", StringComparison.Ordinal) ||
                        segments[i].Contains("MicroServices", StringComparison.Ordinal))
                    {
                        subFolder = segments[i];
                        break;
                    }
                }

                string nestedFolderPath = Path.Combine(protoRootPath, subFolder, type.Name);
                if (!Directory.Exists(nestedFolderPath))
                    Directory.CreateDirectory(nestedFolderPath);

                string filePath = Path.Combine(nestedFolderPath, $"{type.Name}.proto");
                File.WriteAllText(filePath, schema);
            }
        }
        catch (Exception ex)
        {
            LogError(logger, ex, "Error exporting Proto files: {Message}", ex.Message);
        }
    }

    public static void ExportStandaloneProtoFileOnDev(this IApplicationBuilder app, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(assembly);
        app.ExportStandaloneProtoFileOnDev([assembly]);
    }

    public static void ExportStandaloneProtoFileOnDev(this IApplicationBuilder app, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(assemblies);

        if (!EApplicationConfiguration.IsDevEnvironment.GetAppSettingConfig().AsDefaultBool())
            return;

        var logger = ResolveLogger(app);
        string currentDir = Directory.GetCurrentDirectory();
        string protoRootPath = Path.Combine(currentDir, "proto");

        try
        {
            var exportedFiles = ExportStandaloneProtoFiles(protoRootPath, logger, assemblies);
            if (exportedFiles.Count == 0)
            {
                LogInformation(logger, "[Proto Export] No ServiceContract interfaces found.");
            }
        }
        catch (Exception ex)
        {
            LogError(logger, ex, "[Proto Export] Critical error during export: {Message}", ex.Message);
        }
    }

    /// <summary>
    /// Exports standalone Google Proto3 schema files (zero BCL dependencies, snake_case fields)
    /// for all Code-First <see cref="ServiceContractAttribute"/> interfaces declared in or implemented by the supplied assemblies.
    /// </summary>
    public static IReadOnlyList<string> ExportStandaloneProtoFiles(
        string outputRootPath,
        params Assembly[] assemblies) =>
        ExportStandaloneProtoFiles(outputRootPath, logger: null, assemblies);

    /// <summary>
    /// Generates a standalone Google Proto3 schema string from a Code-First <see cref="ServiceContractAttribute"/> interface.
    /// </summary>
    public static string GenerateStandaloneProtoSchema(Type serviceContractType)
    {
        ArgumentNullException.ThrowIfNull(serviceContractType);
        var generator = new SchemaGenerator();
        string rawSchema = generator.GetSchema(serviceContractType);
        return SanitizeSchemaForUniversalCompatibility(rawSchema);
    }

    /// <summary>
    /// Discovers all distinct <see cref="ServiceContractAttribute"/> interfaces declared in or implemented by types in the given assemblies.
    /// </summary>
    public static IReadOnlyList<Type> DiscoverServiceContracts(params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        var discovered = new HashSet<Type>();

        foreach (Assembly assembly in assemblies)
        {
            if (assembly == null)
                continue;

            foreach (Type type in GetLoadableTypes(assembly))
            {
                if (type.IsInterface && HasServiceContractAttribute(type))
                {
                    discovered.Add(type);
                    continue;
                }

                if (type.IsClass && !type.IsAbstract)
                {
                    foreach (Type iface in type.GetInterfaces())
                    {
                        if (HasServiceContractAttribute(iface))
                            discovered.Add(iface);
                    }
                }
            }
        }

        return discovered
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
    }

    private static IReadOnlyList<string> ExportStandaloneProtoFiles(
        string protoRootPath,
        ILogger? logger,
        params Assembly[] assemblies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(protoRootPath);
        ArgumentNullException.ThrowIfNull(assemblies);

        if (Directory.Exists(protoRootPath))
            Directory.Delete(protoRootPath, true);

        Directory.CreateDirectory(protoRootPath);

        var contractTypes = DiscoverServiceContracts(assemblies);
        if (contractTypes.Count == 0)
            return [];

        var generator = new SchemaGenerator();
        var exportedFiles = new List<string>(contractTypes.Count);

        foreach (Type type in contractTypes)
        {
            try
            {
                string rawSchema = generator.GetSchema(type);
                string sanitizedSchema = SanitizeSchemaForUniversalCompatibility(rawSchema);
                string targetFolder = ResolveProtoFolderPath(type, sanitizedSchema, protoRootPath);

                if (!Directory.Exists(targetFolder))
                    Directory.CreateDirectory(targetFolder);

                string filePath = Path.Combine(targetFolder, $"{type.Name}.proto");
                File.WriteAllText(filePath, sanitizedSchema);
                exportedFiles.Add(filePath);

                LogInformation(logger, "[Proto Export] Successfully generated: {FilePath}", filePath);
            }
            catch (Exception ex)
            {
                LogError(logger, ex, "[Proto Export] Failed to generate schema for {TypeName}: {Message}", type.Name, ex.Message);
            }
        }

        return exportedFiles;
    }

    private static bool HasServiceContractAttribute(Type type) =>
        type.GetCustomAttributes(inherit: true)
            .Any(a => a.GetType().Name.EndsWith(nameof(ServiceContractAttribute), StringComparison.Ordinal));

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t != null)!;
        }
    }

    private static ILogger? ResolveLogger(IApplicationBuilder app) =>
        app.ApplicationServices.GetService<ILoggerFactory>()?.CreateLogger(nameof(AutoGenerateGrpcProtoExtensions));

    private static void LogInformation(ILogger? logger, string message, params object?[] args)
    {
        if (logger != null)
        {
            logger.LogInformation(message, args);
            return;
        }

        Trace.TraceInformation(message);
    }

    private static void LogError(ILogger? logger, Exception ex, string message, params object?[] args)
    {
        if (logger != null)
        {
            logger.LogError(ex, message, args);
            return;
        }

        Trace.TraceError($"{message} | {ex}");
    }

    public static string SanitizeSchemaForUniversalCompatibility(string schema)
    {
        if (string.IsNullOrWhiteSpace(schema))
            return schema;

        schema = Regex.Replace(schema, @"^\s*import\s+""[^""]+"";\s*", "", RegexOptions.Multiline);
        schema = Regex.Replace(schema, @"(\.)?bcl\.DateTime\b", "string", RegexOptions.IgnoreCase);
        schema = Regex.Replace(schema, @"(\.)?bcl\.Guid\b", "string", RegexOptions.IgnoreCase);
        schema = Regex.Replace(schema, @"(\.)?bcl\.Decimal\b", "string", RegexOptions.IgnoreCase);
        schema = Regex.Replace(schema, @"(\.)?bcl\.TimeSpan\b", "string", RegexOptions.IgnoreCase);
        schema = Regex.Replace(schema, @"(\.)?bcl\.NetObjectProxy\b", "bytes", RegexOptions.IgnoreCase);

        schema = Regex.Replace(schema, @"\s*//\s*default value could not be applied[^\n]*", "");
        schema = Regex.Replace(schema, @"\s*//\s*proto3 requires a zero value[^\n]*", "");
        schema = Regex.Replace(schema, @"\s*//\s*this is a composite/flags enumeration[^\n]*", "");
        schema = Regex.Replace(schema, @"^\s*//\s*schema for protobuf-net[^\n]*", "", RegexOptions.Multiline);

        schema = Regex.Replace(schema, @"^package\s+([a-zA-Z0-9_.]+)\s*;", match =>
            $"package {match.Groups[1].Value.ToLower()};", RegexOptions.Multiline);

        schema = Regex.Replace(schema, @"^\s*(repeated\s+)?([a-zA-Z0-9_]+)\s+([A-Z][a-zA-Z0-9_]*)\s*=\s*(\d+)\s*;",
            match =>
            {
                string repeatedKeyword = match.Groups[1].Value;
                string type = match.Groups[2].Value.Trim();
                string fieldName = match.Groups[3].Value;
                string number = match.Groups[4].Value;
                string snakeCaseName = Regex.Replace(fieldName, @"([a-z0-9])([A-Z])", "$1_$2").ToLower();
                return $"  {repeatedKeyword}{type} {snakeCaseName} = {number};";
            }, RegexOptions.Multiline);

        schema = Regex.Replace(schema, @"^\s+([A-Z][a-zA-Z0-9_]*)\s*=\s*(\d+)\s*;", match =>
        {
            string enumName = match.Groups[1].Value;
            string number = match.Groups[2].Value;
            string upperSnakeName = Regex.Replace(enumName, @"([a-z0-9])([A-Z])", "$1_$2").ToUpper();
            return $"  {upperSnakeName} = {number};";
        }, RegexOptions.Multiline);

        schema = Regex.Replace(schema, @"\n\s*\n\s*\n+", "\n\n");
        return schema.Trim();
    }

    private static string ResolveProtoFolderPath(Type type, string schema, string protoRootPath)
    {
        var packageMatch = Regex.Match(schema, @"^\s*package\s+([a-zA-Z0-9_.]+)\s*;", RegexOptions.Multiline);
        if (packageMatch.Success)
        {
            string packageName = packageMatch.Groups[1].Value;
            return Path.Combine(protoRootPath, packageName.Replace('.', Path.DirectorySeparatorChar));
        }

        string nameSpace = type.Namespace ?? string.Empty;
        string subFolder = "Contracts";
        string[] segments = nameSpace.Split('.');
        for (int i = segments.Length - 1; i >= 0; i--)
        {
            string segment = segments[i];
            if (segment.Contains("Controllers", StringComparison.Ordinal) ||
                segment.Contains("MicroServices", StringComparison.Ordinal) ||
                segment.Contains("Services", StringComparison.Ordinal) ||
                segment.Contains("Contracts", StringComparison.Ordinal))
            {
                subFolder = segment;
                break;
            }
        }

        return Path.Combine(protoRootPath, subFolder, type.Name);
    }
}
