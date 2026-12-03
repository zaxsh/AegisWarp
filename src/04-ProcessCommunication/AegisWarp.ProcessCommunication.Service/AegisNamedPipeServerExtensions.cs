using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using AegisWarp.ProcessCommunication.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using ProtoBuf.Grpc.Server;

namespace AegisWarp.ProcessCommunication.Service;

public static class AegisNamedPipeServerExtensions
{
    public static PipeSecurity CreateDefaultPipeSecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(NamedPipeConfiguration.AuthenticatedUsersSid),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        SecurityIdentifier? currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is not null)
        {
            security.AddAccessRule(new PipeAccessRule(
                currentUser,
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
        }

        return security;
    }

    public static IWebHostBuilder ConfigureAegisNamedPipeKestrel(
        this IWebHostBuilder webHost,
        string pipeName,
        PipeSecurity? pipeSecurity = null)
    {
        ArgumentNullException.ThrowIfNull(webHost);
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);

        webHost.ConfigureKestrel(options =>
        {
            options.ListenNamedPipe(pipeName, listenOptions =>
            {
                listenOptions.Protocols = HttpProtocols.Http2;
            });
        });

        webHost.UseNamedPipes(options =>
        {
            options.CurrentUserOnly = false;
            options.PipeSecurity = pipeSecurity ?? CreateDefaultPipeSecurity();
        });

        return webHost;
    }

    public static WebApplication MapAegisGrpcEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseMiddleware<NamedPipeAuthorizationMiddleware>();
        app.MapGrpcService<AegisControlGrpcService>();
        app.MapGrpcService<AegisStreamGrpcService>();
        return app;
    }
}
