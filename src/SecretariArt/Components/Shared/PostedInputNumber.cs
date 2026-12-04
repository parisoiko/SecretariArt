using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

namespace SecretariArt.Components.Shared;

// InputNumber that, after a refused post, writes back what was sent even when it wasn't a number ("1.5", "abc"), as
// InputNumber does by itself in a form without a FormName, so the box shows what was typed when the browser can show
// it ("1.5"; a number box clears "abc"). With a FormName the form mapping keeps no attempted value, so the server
// wrote the box empty (QA, W3; see PostedValueValidator).
public class PostedInputNumber<TValue> : InputNumber<TValue>
{
    [CascadingParameter] private HttpContext? HttpContext { get; set; }

    protected override string? FormatValueAsString(TValue? value)
    {
        if (value == null && HttpContext is { Request.HasFormContentType: true } http
            && http.Request.Form[NameAttributeValue].ToString() is { Length: > 0 } posted)
        {
            return posted;
        }
        return base.FormatValueAsString(value);
    }
}
