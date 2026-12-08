using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;

namespace IbdaaAtelier.Web.Services;

// Opt-in response contract for interactive HTML forms. Existing API and native POST callers are unchanged.
public sealed class AtelierFormResultFilter(IUrlHelperFactory urls) : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        var http = context.HttpContext;
        if (!HttpMethods.IsPost(http.Request.Method) || http.Request.Headers["X-Atelier-Form"] != "1")
            return;

        if (context.Result is RedirectToActionResult redirect)
        {
            var url = urls.GetUrlHelper(context);
            var destination = url.Action(new UrlActionContext
            {
                Action = redirect.ActionName,
                Controller = redirect.ControllerName,
                Values = redirect.RouteValues,
                Fragment = redirect.Fragment
            });
            if (!string.IsNullOrEmpty(destination) && url.IsLocalUrl(destination))
                context.Result = new JsonResult(new { saved = true, destination });
            return;
        }

        if (context.Result is ViewResult)
        {
            var errors = context.ModelState.Values.SelectMany(value => value.Errors)
                .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage)
                    ? "Invalid form details." : error.ErrorMessage).Distinct().Take(12).ToArray();
            context.Result = new JsonResult(new { saved = false, errors })
            {
                StatusCode = http.Response.StatusCode >= 400 ? http.Response.StatusCode : 400
            };
        }
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}
