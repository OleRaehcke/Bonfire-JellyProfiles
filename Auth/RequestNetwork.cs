using System;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Jellyfin.Profiles.Auth
{
    /// <summary>
    /// Resolve forwarding with the host's actual options. Our startup middleware runs
    /// before Jellyfin processes the headers, while controllers run afterwards.
    /// </summary>
    public static class RequestNetwork
    {
        public static (IPAddress? Address, bool IsLocal) Read(HttpContext context, Func<IPAddress, bool> isLocal)
        {
            var address = context.Connection.RemoteIpAddress;
            var options = (context.RequestServices?.GetService(typeof(IOptions<ForwardedHeadersOptions>))
                as IOptions<ForwardedHeadersOptions>)?.Value;
            var header = options?.ForwardedForHeaderName ?? "X-Forwarded-For";
            var forwarded = context.Request.Headers[header];
            if (forwarded.Count == 0)
                return (address, address != null && isLocal(address));

            // An unknown proxy on the LAN must not make all remote visitors local.
            // Never interpret a raw X-Forwarded-For value as evidence of trust.
            if (options == null || (options.ForwardedHeaders & ForwardedHeaders.XForwardedFor) == 0)
                return (address, false);

            var probe = new DefaultHttpContext();
            probe.Connection.RemoteIpAddress = address;
            foreach (var item in context.Request.Headers) probe.Request.Headers[item.Key] = item.Value;
            probe.Request.Host = context.Request.Host;
            probe.Request.Scheme = context.Request.Scheme;
            new ForwardedHeadersMiddleware(_ => System.Threading.Tasks.Task.CompletedTask,
                NullLoggerFactory.Instance, Options.Create(options)).ApplyForwarders(probe);

            // ForwardedHeadersMiddleware consumes a header only after validating the
            // sending proxy. Keep the same options object for .NET 9/10 compatibility.
            if (probe.Request.Headers[header].ToString() == forwarded.ToString())
                return (address, false);
            address = probe.Connection.RemoteIpAddress;
            return (address, address != null && isLocal(address));
        }
    }
}
