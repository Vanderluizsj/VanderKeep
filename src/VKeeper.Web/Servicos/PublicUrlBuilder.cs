using Microsoft.AspNetCore.Mvc;
using VKeeper.Infraestrutura.Servicos;

namespace VKeeper.Web.Servicos;

public static class PublicUrlBuilder
{
    public static string? BuildAbsoluteUrl(
        IUrlHelper urlHelper,
        HttpRequest request,
        EmailSettings emailSettings,
        string action,
        string controller,
        object? routeValues = null)
    {
        ArgumentNullException.ThrowIfNull(urlHelper);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(emailSettings);

        if (!string.IsNullOrWhiteSpace(emailSettings.PublicBaseUrl) &&
            Uri.TryCreate(emailSettings.PublicBaseUrl.Trim(), UriKind.Absolute, out var publicBaseUri) &&
            (publicBaseUri.Scheme == Uri.UriSchemeHttp || publicBaseUri.Scheme == Uri.UriSchemeHttps))
        {
            var relativePath = urlHelper.Action(action, controller, routeValues);
            if (!string.IsNullOrWhiteSpace(relativePath))
            {
                return new Uri(publicBaseUri, relativePath).AbsoluteUri;
            }
        }

        return urlHelper.Action(action, controller, routeValues, request.Scheme);
    }
}
