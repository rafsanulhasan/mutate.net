namespace MutateNet.Mtp.Dependencies;

/// <summary>What code can do that its own IL does not show.</summary>
[Flags]
internal enum Reach
{
    None = 0,

    /// <summary>It finds code by reflection, so it may run any code of the application.</summary>
    AnyCode = 1,

    /// <summary>It reads files, which may be any of the repository.</summary>
    Files = 2,

    /// <summary>It depends on something that cannot be looked at: another process, a server, an environment variable.</summary>
    Outside = 4,
}

/// <summary>Tells from the name of a library member what calling it can reach.</summary>
internal static class LibraryReach
{
    private static readonly HashSet<string> s_files = new(StringComparer.Ordinal)
    {
        "System.IO.File", "System.IO.Directory", "System.IO.FileInfo", "System.IO.DirectoryInfo", "System.IO.FileStream", "System.IO.FileSystemWatcher",
        "System.IO.Compression.ZipFile", "System.IO.MemoryMappedFiles.MemoryMappedFile", "System.IO.RandomAccess",
    };

    private static readonly HashSet<string> s_outside = new(StringComparer.Ordinal)
    {
        "System.Diagnostics.Process", "System.Net.Sockets.Socket", "System.Net.Sockets.TcpClient", "System.Net.Sockets.TcpListener", "System.Net.Sockets.UdpClient",
        "System.Net.WebSockets.ClientWebSocket", "System.Net.WebClient", "System.Net.WebRequest", "System.Net.HttpWebRequest", "System.Net.Dns",
        "System.IO.Pipes.NamedPipeClientStream", "System.Net.Mail.SmtpClient",
    };

    // Clients of servers.
    private static readonly string[] s_clients =
    [
        "Npgsql", "Microsoft.Data.SqlClient", "System.Data.SqlClient", "System.Data.Odbc", "MySql", "MySqlConnector", "Oracle.", "MongoDB.", "StackExchange.Redis",
        "Testcontainers", "Confluent.Kafka", "RabbitMQ.", "Azure.", "AWSSDK.", "Google.Cloud.", "Elastic.", "Grpc.Net.Client",
    ];

    private static readonly HashSet<string> s_typeSearch = new(StringComparer.Ordinal)
    {
        "GetType", "GetMethod", "GetMethods", "GetMember", "GetMembers", "GetProperty", "GetProperties", "GetField", "GetFields", "GetConstructor", "GetConstructors",
        "GetEvent", "GetEvents", "GetNestedType", "GetNestedTypes", "GetInterface", "GetInterfaces", "InvokeMember", "MakeGenericType", "get_Assembly", "get_Module",
        "GetRuntimeMethod", "GetRuntimeMethods", "GetRuntimeProperty", "GetRuntimeProperties", "GetRuntimeField", "GetRuntimeFields", "GetTypeInfo",
    };

    /// <param name="assembly">The assembly that the member's type is referenced from.</param>
    /// <param name="type">The member's type.</param>
    /// <param name="member">The member's name.</param>
    /// <param name="parameters">Its parameter types.</param>
    /// <param name="isStatic">Whether it is static.</param>
    public static Reach Of(string assembly, string type, string member, IReadOnlyList<string> parameters, bool isStatic)
    {
        if (s_clients.Any(c => assembly.StartsWith(c, StringComparison.Ordinal)) || s_outside.Contains(type))
        {
            return Reach.Outside;
        }

        if (s_files.Contains(type) || (type is "System.IO.StreamReader" or "System.IO.StreamWriter" && member == ".ctor" && parameters is ["System.String", ..]))
        {
            return Reach.Files;
        }

        // Its web framework finds controllers, pages and hubs itself. Components are named where they are used, but for the router's, which gets an assembly.
        if (assembly.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) && !assembly.StartsWith("Microsoft.AspNetCore.Components", StringComparison.Ordinal))
        {
            return Reach.AnyCode;
        }

        return type switch
        {
            "System.Environment" when member is "GetEnvironmentVariable" or "GetEnvironmentVariables" or "ExpandEnvironmentVariables" => Reach.Outside,
            // With a handler of its own it need not leave the process.
            "System.Net.Http.HttpClient" when member == ".ctor" && parameters.Count == 0 => Reach.Outside,
            "System.Net.Http.HttpClientHandler" or "System.Net.Http.SocketsHttpHandler" when member == ".ctor" => Reach.Outside,
            // Object.GetType is on System.Object; the static one finds a type by its name.
            "System.Type" when s_typeSearch.Contains(member) && (member != "GetType" || isStatic) => Reach.AnyCode,
            "System.Reflection.Assembly" when !member.StartsWith("GetManifestResource", StringComparison.Ordinal) && member is not ("get_Location" or "get_FullName" or "GetName") => Reach.AnyCode,
            "System.Reflection.RuntimeReflectionExtensions" or "System.Reflection.TypeExtensions" or "System.Reflection.Module" or "System.Reflection.TypeInfo"
                or "System.AppDomain" or "System.Runtime.Loader.AssemblyLoadContext" => Reach.AnyCode,
            "System.Activator" when parameters.Count > 0 => Reach.AnyCode,
            _ => type.StartsWith("Microsoft.CSharp.RuntimeBinder.", StringComparison.Ordinal) ? Reach.AnyCode : Reach.None,
        };
    }
}
