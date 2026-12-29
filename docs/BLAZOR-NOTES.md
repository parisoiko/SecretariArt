# Learning Blazor: notes from moving SecretariArt off MVC

Milestone 7 moved SecretariArt's front end from ASP.NET Core MVC (controllers and Razor views) to Blazor, one small
step at a time. Each section below is one step: the Blazor ideas it introduces, where to find them in our code, and the
MVC piece they replaced. Paths are relative to `src/SecretariArt/`. Section 22c looks back over the whole move; 22d
and 22e close the milestone (release checks, then the final QA run). Milestone 7 is done. Section 23 and later
cover Blazor features met in later milestones.

The plan in one paragraph: pages render on the server, like MVC views do ("static server-side rendering", static SSR).
Interactivity is added only where it helps, as "islands": **Interactive Server** where the page needs live server data,
and **WebAssembly** where the work can happen in the browser. MVC and Blazor ran side by side until the last MVC page
had moved (step 16), and MVC was removed in step 17.

## Contents

1. [Hosting Blazor next to MVC, and the first page](#1-hosting-blazor-next-to-mvc-and-the-first-page)
2. [Layouts and navigation as components](#2-layouts-and-navigation-as-components)
3. [The first form: Forgot your password?](#3-the-first-form-forgot-your-password)
4. [Signing in and out](#4-signing-in-and-out)
5. [Pages that load data: Notifications and My payments](#5-pages-that-load-data-notifications-and-my-payments)
6. [Home: partials become child components](#6-home-partials-become-child-components)
7. [Joining, requesting an organisation, and the platform pages](#7-joining-requesting-an-organisation-and-the-platform-pages)
8. [My account: two forms on one page](#8-my-account-two-forms-on-one-page)
9. [The admin area: a nested layout, sections, and Members](#9-the-admin-area-a-nested-layout-sections-and-members)
9b. [Members' actions: an endpoint, a page and a form](#9b-members-actions-an-endpoint-a-page-and-a-form)
10. [Classrooms and Bundles: one page for "new" and "edit"](#10-classrooms-and-bundles-one-page-for-new-and-edit)
11. [Courses: a page with four kinds of form](#11-courses-a-page-with-four-kinds-of-form)
12. [Enrolments: a search in the address, and an endpoint two pages share](#12-enrolments-a-search-in-the-address-and-an-endpoint-two-pages-share)
13. [Rules: one big EditForm, with a script beside it](#13-rules-one-big-editform-with-a-script-beside-it)
14. [Schedule and drafts: shared components, one form for many buttons](#14-schedule-and-drafts-shared-components-one-form-for-many-buttons)
15. [Payments: amounts typed as text, a shared roster, an endpoint for many forms](#15-payments-amounts-typed-as-text-a-shared-roster-an-endpoint-for-many-forms)
15b. [A student's page in the books: the last MVC admin page](#15b-a-students-page-in-the-books-the-last-mvc-admin-page)
16. [My schedule: the last MVC page](#16-my-schedule-the-last-mvc-page)
17. [MVC removed, enhanced navigation back on](#17-mvc-removed-enhanced-navigation-back-on)
18. [Interactive Server: a live clash check on the class form](#18-interactive-server-a-live-clash-check-on-the-class-form)
19. [WebAssembly: the client project, and the Rules summary in the browser](#19-webassembly-the-client-project-and-the-rules-summary-in-the-browser)
20. [WebAssembly: the people filter, copying a link, and code shared with the server](#20-webassembly-the-people-filter-copying-a-link-and-code-shared-with-the-server)
21. [WebAssembly: the payment forms' toggles, and two-way binding](#21-webassembly-the-payment-forms-toggles-and-two-way-binding)
22. [Field errors a screen reader can follow](#22-field-errors-a-screen-reader-can-follow)
22b. [Component tests](#22b-component-tests)
22c. [Looking back: what milestone 7 changed, and where to go next](#22c-looking-back-what-milestone-7-changed-and-where-to-go-next)
22d. [Release checks](#22d-release-checks)
22e. [The final QA run](#22e-the-final-qa-run)
23. [After milestone 7: a component rendered to a string (the email layout)](#23-after-milestone-7-a-component-rendered-to-a-string-the-email-layout)
24. [After milestone 7: which form was posted (email settings)](#24-after-milestone-7-which-form-was-posted-email-settings)
25. [After milestone 7: two languages (Greek step 1)](#25-after-milestone-7-two-languages-greek-step-1)
26. [After milestone 7: messages in the reader's language (Greek step 2)](#26-after-milestone-7-messages-in-the-readers-language-greek-step-2)
27. [After milestone 7: store the facts, word them when shown (Greek step 3)](#27-after-milestone-7-store-the-facts-word-them-when-shown-greek-step-3)
28. [After milestone 7: islands in two languages, and names inside sentences (Greek step 4)](#28-after-milestone-7-islands-in-two-languages-and-names-inside-sentences-greek-step-4)
29. [After milestone 7: a sentence kept as its facts (Greek step 5)](#29-after-milestone-7-a-sentence-kept-as-its-facts-greek-step-5)
30. [After milestone 7: words for a reader you haven't met yet (Greek step 6)](#30-after-milestone-7-words-for-a-reader-you-havent-met-yet-greek-step-6)
31. [After milestone 7: a language that travels with the data (Greek step 7)](#31-after-milestone-7-a-language-that-travels-with-the-data-greek-step-7)
32. [After milestone 7: guard on the last thing loaded (Greek step 8)](#32-after-milestone-7-guard-on-the-last-thing-loaded-greek-step-8)
33. [After milestone 7: a file to download from a static page (calendar step 1)](#33-after-milestone-7-a-file-to-download-from-a-static-page-calendar-step-1)
34. [After milestone 7: one island on two pages, and buttons with a limit of their own (calendar step 2)](#34-after-milestone-7-one-island-on-two-pages-and-buttons-with-a-limit-of-their-own-calendar-step-2)
35. [After milestone 7: a setting on a page, and a job that waits for 02:00 (clean-up step 2)](#35-after-milestone-7-a-setting-on-a-page-and-a-job-that-waits-for-0200-clean-up-step-2)
36. [After milestone 7: one line, two pages, and a 404 that tells nothing (membership history step 4)](#36-after-milestone-7-one-line-two-pages-and-a-404-that-tells-nothing-membership-history-step-4)
37. [After milestone 7: pages you move through by links, and a header the page sets (membership history step 5)](#37-after-milestone-7-pages-you-move-through-by-links-and-a-header-the-page-sets-membership-history-step-5)

---

## 1. Hosting Blazor next to MVC, and the first page

**What moved:** the error pages (`/error/404`, `/error/429`…): `Controllers/ErrorController.cs` and
`Views/Error/Show.cshtml` became `Components/Pages/Error.razor`.

### A component is a class
A `.razor` file compiles to a C# class (`Error.razor` becomes `SecretariArt.Components.Pages.Error`). The markup
renders it, and the `@code { }` block is the rest of the class: fields, properties and methods. An MVC view has a
controller in front of it that gets the data, then the view displays it. A component does both itself: it can
`@inject` services and load its own data. (From step 5 on we'll still keep business rules in the services, so pages
stay thin.)

### `@page` makes a component a page
`@page "/error/{StatusCode:int}"` registers the component as an endpoint for that URL. That is what
`[Route("error/{statusCode:int}")]` did on the controller action. The route values arrive as parameters: a property
with `[Parameter]` and the same name (`StatusCode`). The `:int` constraint works the same as in MVC routes.

### The root: `App.razor`, `Routes.razor`, `_Imports.razor`
- `Components/App.razor` is the whole HTML document: `<html>`, `<head>`, `<body>`. It is what `_Head.cshtml` and the
  `<html>` part of `_Layout.cshtml` were. `<HeadOutlet />` is where pages put their `<title>`: a page writes
  `<PageTitle>Not found · SecretariArt</PageTitle>`, where an MVC view wrote `ViewData["Title"]`.
- `Components/Routes.razor` holds the router. It finds the component whose `@page` matches the URL and renders it in
  its layout (`RouteView`, with `DefaultLayout` for pages that don't name one).
- `Components/_Imports.razor` lists the `@using`s every component gets, like `Views/_ViewImports.cshtml`.
- `<script src="_framework/blazor.web.js">` is Blazor's script. For static pages it adds "enhanced navigation": links
  and form posts swap the page content without a full reload. Interactivity comes later.

### Layouts are components too
`Components/Layout/AuthLayout.razor` is the Blazor `_AuthLayout.cshtml`. A layout inherits `LayoutComponentBase`, and
the page appears where it writes `@Body` (MVC: `@RenderBody()`). A page picks its layout with `@layout AuthLayout`
(MVC: `Layout = "_AuthLayout"`). One difference: the `<body>` tag belongs to `App.razor`, not to the layout. The old
`body.auth` background became a wrapper, `<div class="auth-screen">`. The logo partial became a component,
`Components/Shared/Logo.razor`, used as `<Logo />`.

### Where the request is: `[CascadingParameter] HttpContext`
In static SSR a component renders inside an ordinary HTTP request. A component can ask for that request with
`[CascadingParameter] public HttpContext HttpContext { get; set; }`, which is how the error page sets
`Response.StatusCode` and the `Retry-After` header, as the controller did. (This only works in static rendering:
interactive components run outside any request, which matters in step 18.)

### Component lifecycle: `OnInitialized`
Work to do when the component starts goes in `OnInitialized()` (or `OnInitializedAsync()` for database work). It plays the
role of the controller action's body.

### Wiring it up (`Program.cs`, `Extensions/ServiceCollectionExtensions.cs`)
- `services.AddRazorComponents()` registers Blazor.
- `app.MapRazorComponents<App>()` turns every `@page` component into an endpoint, next to `MapControllerRoute`. A URL is
  served by whichever one claims it, so each step deletes the MVC action when its page moves.
- `app.UseAntiforgery()` checks the anti-forgery token on Blazor form posts. MVC forms use a global filter instead; it
  goes away when MVC does.

### Two gotchas, both about error pages (`Extensions/ErrorPageExtensions.cs`)
1. **The replayed request keeps its method.** The error page is reached by re-running the failed request with a new
   path (`UseStatusCodePagesWithReExecute`). That request is often a POST, for example a sign-in refused by a rate
   limit. A Blazor page only accepts a POST that names one of its forms (step 3), so a small middleware turns re-run
   requests into GETs.
2. **One Blazor render per set of request services.** Re-running into a Blazor page in the same request scope fails
   with "'HttpNavigationManager' already initialized". .NET 10's `createScopeForStatusCodePages: true` gives the
   re-run its own services. Also, when a Blazor page answers 404 it writes no body on purpose, so the status code
   page can fill it in. That's why the 404 still shows the friendly page.

**Try it:** open http://localhost:5100/error/404, then view the source and find `blazor.web.js`. The tests are in
`tests/SecretariArt.Tests/Integration/HostingTests.cs` (`ErrorPages_ShowTheFriendlyPage_…`).

---

## 2. Layouts and navigation as components

**What moved:** the "no access" page (`/account/access-denied`) became `Components/Pages/AccessDenied.razor`, and it
replaces `AccountController.AccessDenied` and its view. For it, the app's main layout and navigation now exist as
components.

### The main layout: `Components/Layout/MainLayout.razor`
This is the Blazor `_Layout.cshtml`: skip link, navigation bar, account menu, and `<main>` with `@Body` where the page
goes. It's the router's `DefaultLayout` (`Routes.razor`), so every Blazor page gets it unless it names another one.
The admin layout (sidebar, organisation switcher) comes with the first admin page, in step 9.

### A view component becomes a plain component: `MainNav.razor`
MVC needed a `ViewComponent` class plus a view (`ViewComponents/MainNavViewComponent.cs`,
`Views/Shared/Components/MainNav/Default.cshtml`) to give the layout a part with its own data. In Blazor every component
can do that. `MainNav` injects its services (`@inject ICurrentUserMemberships …`), loads the roles and the unread count
in `OnInitializedAsync`, and the layout uses it as `<MainNav />`. The MVC pair stays until the last MVC page has gone.

### `NavLink`: the active link from the URL
`<NavLink class="nav-link" href="admin">` renders an `<a>` and adds the `active` class when the current URL starts with
its `href`. `Match="NavLinkMatch.All"` on Home means "only exactly /". The MVC version compared controller names, and
needed a list of every admin controller to keep "Administration" lit. A prefix match on `/admin` does that for free.

### Choosing a layout at run time: `LayoutView` (`AnyoneLayout.razor`)
`@layout` is fixed when the component is compiled, but the error and no-access pages should show the navigation to
signed-in people and the sign-in layout to visitors. `AnyoneLayout` is a layout whose only job is to choose:
`<LayoutView Layout="@(signedIn ? typeof(MainLayout) : typeof(AuthLayout))">@Body</LayoutView>`. Pages that need it
write `@layout AnyoneLayout`.

### Forms that post to MVC: `<AntiforgeryToken />`
The account menu's "Sign out" is still an MVC action until step 4. The Blazor layout posts to it with a plain HTML
`<form action="account/logout" method="post">`. `<AntiforgeryToken />` writes the same hidden
`__RequestVerificationToken` that MVC forms carry, because both use ASP.NET Core's one anti-forgery system, so MVC
accepts it. `data-enhance="false"` makes it a normal browser post: Blazor's enhanced form handling is for posts that a
Blazor page answers. The test is `BlazorPages_UseTheMainLayout_WhoseSignOutWorks` in `HostingTests.cs`.

### Scripts: once per page load, listening on the document (`wwwroot/js/site.js`)
With enhanced navigation, Blazor swaps the page content in place: `<script>` blocks inside a page don't run again,
and a script that attached handlers to elements would lose them. So shared behaviour goes in `site.js`, loaded once by
`App.razor` (and by the MVC `_Layout`), and listens on `document`, which never changes. The data-confirm check ("Delete
Main stage?") moved there from an inline script. It listens in the capture phase and stops the event when the answer
is "Cancel", so Blazor's own submit handling never sees a refused form. Bootstrap's menus work the same way, since they
listen on the document too.

**Try it:** sign in as Eleni and open http://localhost:5100/admin/2/members (Patras isn't hers). The no-access page
has her navigation and account menu, and "Sign out" works from it.

---

## 3. The first form: "Forgot your password?"

**What moved:** `/account/forgot-password` and its "Check your email" answer became
`Components/Pages/Account/ForgotPassword.razor`. It replaces the two `AccountController.ForgotPassword` actions and the
views `ForgotPassword.cshtml` and `ForgotPasswordSent.cshtml`. Sending the link moved into a service,
`Services/PasswordResetService.cs`, because a page, like a controller, shouldn't hold business logic.

### `EditForm` and `[SupplyParameterFromForm]`
```razor
<EditForm Model="Input" FormName="forgot-password" OnValidSubmit="SendAsync" method="post">
    <DataAnnotationsValidator />
    <InputText id="email" @bind-Value="Input!.Email" class="form-control" />
    <ValidationMessage For="() => Input!.Email" />
</EditForm>

@code {
    [SupplyParameterFromForm] private ForgotPasswordViewModel? Input { get; set; }
    protected override void OnInitialized() => Input ??= new ForgotPasswordViewModel();
}
```
- On a plain **GET**, `Input` is null, so `OnInitialized` creates an empty model, or one with the email from the link.
- On a **POST**, Blazor fills `Input` from the posted fields **before** `OnInitialized` runs, so `??=` keeps it. Then the
  form validates it and calls `OnValidSubmit`, or shows the messages. This replaces MVC's model binding of the action's
  `model` parameter and the `if (!ModelState.IsValid) return View(model);` dance.
- The same view model (`ViewModels/AccountViewModels.cs`) and its `[Required]` and `[EmailAddress]` attributes are
  reused: `<DataAnnotationsValidator />` reads them.
- `InputText` with `@bind-Value` writes the `<input>` with the current value and the right `name`. `ValidationMessage`
  shows that field's errors. `class="invalid-feedback d-block"` is passed on to each message, so it looks as before.

### What the browser receives
View the page's source and you'll find:
```html
<form method="post" action="/account/forgot-password?email=…">
  <input type="hidden" name="_handler" value="forgot-password" />
  <input type="hidden" name="__RequestVerificationToken" value="…" />
  <input id="email" name="Input.Email" class="form-control valid" value="…" />
```
- **`_handler`** is the `FormName`. One page can hold several forms, and Blazor uses this to know which one was posted.
  A POST without it is refused, which is why error pages are re-run as GETs (step 1).
- **The anti-forgery token** is added by `EditForm` itself; there's no `asp-antiforgery` or global filter to think about.
- **Field names** carry the property's name: `Input.Email`. That is why the tests now post `Input.Email`.
- No `action` was written: a Blazor form posts back to its own page, query string included.

### Validation happens on the server now
The MVC pages used jQuery Validation to show messages before posting. Static Blazor pages have no client-side
validation: the form posts, the server checks it, and the page comes back with the messages. On a fast site that's a
fraction of a second, and it's the same check either way. (Interactive islands, from step 18, validate as you type.)

### The page renders differently after a post
"Check your email" isn't a second page or a redirect. `SendAsync` sets `sentTo`, and the markup shows the other half
(`@if (sentTo == null) { … } else { … }`). That's what the MVC action did with `return View("ForgotPasswordSent", …)`.

### Query strings: `[SupplyParameterFromQuery]`
`[SupplyParameterFromQuery(Name = "email")] private string? EmailFromLink { get; set; }` reads `?email=` from the
sign-in page's "Forgot your password?" link. MVC got it as an action parameter.

### A component for reused markup: `<EmailText Value="…" />`
`@Html.Email(...)` was an MVC HTML helper: it wraps email addresses at "@" and ".". Components can't use HTML helpers,
so the splitting moved into a plain method (`HtmlEmailExtensions.BreakPoints`), used by both the helper and the new
`Components/Shared/EmailText.razor`. A component parameter (`[Parameter] public string? Value`) is what a partial's
`@model` was.

### Rate limits on a Blazor page (`Extensions/RateLimiting.cs`)
`@attribute [EnableRateLimiting(RateLimitPolicies.AccountRecovery)]` puts the limit on the page's endpoint, and one
endpoint answers both the GET and the POST. With MVC the attribute sat on the POST action alone. So the form limits now
let GETs through, and only posting counts: opening the page five times doesn't use up the attempts
(`RecoveryLimitTests`). The invite-code limit is the exception: it still counts GETs, because `/join/{code}` links are
how codes would be guessed.

### The tests' form helper (`tests/.../Integration/SecretariArtFactory.cs`)
`SubmitFormAsync` used to copy the first anti-forgery token on the page. Now it finds the form being submitted: by its
action, or by `_handler` for one of several Blazor forms on a page. It copies that form's token and form name, then
the given fields. MVC and Blazor pages are tested the same way.

**Try it:** open http://localhost:5100/account/forgot-password, post it empty, then with an address, and view the
source at each stage.

---

## 4. Signing in and out

**What moved:** sign in, registration and reset password became `Components/Pages/Account/Login.razor`,
`Register.razor` and `ResetPassword.razor`. Sign-out became a small endpoint (`Extensions/AccountEndpoints.cs`).
`AccountController` and its views are gone.

### Why sign-in pages must be static
Signing in writes the sign-in cookie into the response: `SignInManager.PasswordSignInAsync` sets a `Set-Cookie`
header. With static rendering, a form's handler runs inside the HTTP request, before any of the page has been sent,
so headers can still be written. That's why `SignInManager` is used exactly as the controller used it. An interactive
component (from step 18) runs over a live connection after the page has loaded; there's no response left to put a
cookie in. Blazor's own Identity template keeps its account pages static for the same reason.

### Redirects: `NavigationManager.NavigateTo`
`Navigation.NavigateTo("/")` replaces `return RedirectToAction(…)` and `LocalRedirect(…)`. During static rendering it
stops the component (by throwing an exception that Blazor catches, so never wrap it in a `try/catch`), and Blazor
answers with a 302. Its `Location` is absolute (`http://localhost/`), where MVC's was `/`; browsers don't mind.

### `returnUrl` must stay inside the site (`Extensions/LocalUrls.cs`)
`[SupplyParameterFromQuery] private string? ReturnUrl` reads `?returnUrl=…`. Because the form posts back to its own
URL, query string included, the value is there on the POST too. Components have no `Url.IsLocalUrl`, so `LocalUrls`
applies the same rule: `/path` yes, `//other-site` and `/\other-site` no.

### Adding errors after validation: `EditContext` and `ValidationMessageStore`
Some errors only appear after the form is valid: Identity refuses the email ("already an account") or the password
rules. MVC's answer was `ModelState.AddModelError(field, message)`. Blazor's is:
```csharp
editContext = new EditContext(Input);                      // in OnInitialized
serverErrors = new ValidationMessageStore(editContext);
…
serverErrors.Add(() => Input.Email, "There's already an account with this email.");
editContext.NotifyValidationStateChanged();                // in the handler
```
The form then takes `EditContext="editContext"` instead of `Model="Input"`, and `<ValidationMessage For="() => Input.Email">`
shows these messages beside the ones from `DataAnnotationsValidator`. Errors that belong to no field ("Wrong email or
password") are a plain `problem` string shown as an alert, which is what MVC's `asp-validation-summary="ModelOnly"` did.

### Passwords must never come back in the page
`InputText` writes the field's current value into the HTML, and that includes `type="password"`. MVC's
`<input asp-for="Password">` never wrote a password's value. So after a refused form (`OnInvalidSubmit`, or a failed
sign-in) the pages clear the password fields before rendering. The test is `RefusedForms_NeverSendTheTypedPasswordBack`.

### Messages across a redirect: `FlashMessageService` and `<FlashMessages />`
"Your password has been changed" is set by the reset page and shown by the sign-in page after a redirect. MVC used
`TempData["Message"]`. The new `FlashMessageService` keeps using TempData, under the same keys, so MVC and Blazor pages
can pass messages to each other while both exist. One difference: MVC saves TempData after every action by itself,
and outside MVC it has to be saved by hand (`tempData.Save()`). `<FlashMessages />` shows and removes them: it's in
`MainLayout`, and on the sign-in page.

### Sign-out as an endpoint (`MapPost`)
Sign-out has nothing to show, so it isn't a component. It's a "minimal API" endpoint:
`app.MapPost("/account/logout", async (HttpContext context, SignInManager<ApplicationUser> signIn) => …)`. It needs
an anti-forgery check, so it's marked with `RequireAntiforgeryTokenAttribute`. `UseAntiforgery()` then checks the
token, but for a plain endpoint it only *records* the result: Blazor pages and form binding refuse a bad token by
themselves, and this handler has to look (`IAntiforgeryValidationFeature.IsValid`) and answer 400. *Later (step 9b): the mark and the refusal now come together in one helper, `.RequireAntiforgeryToken()` (`Extensions/AntiforgeryEndpoints.cs`), so an endpoint can't have one without the other.*

### One mistake worth knowing
I first wrote the labels as `<DisplayName For="() => Input.Email" />`, expecting a component that reads
`[Display(Name = …)]`. Blazor has no such component. The compiler only warned ("Found markup element with unexpected
name") and rendered it as an unknown, empty HTML element: the labels were blank, and the tests still passed. Treat
Razor warnings (RZ10012) as errors. The labels are plain text now.

**Try it:** sign in with a wrong password and view the source (the password field has no value). Then use "Forgot your
password?", follow the link from `src/SecretariArt/App_Data/mail`, and see the message on the sign-in page.

---

## 5. Pages that load data: Notifications and My payments

**What moved:** `notifications` and `payments` became `Components/Pages/Notifications.razor` and
`Components/Pages/MyPayments.razor`. `NotificationsController`, `MyPaymentsController`, their views and
`MyPaymentsViewModel` are gone. They are the first Blazor pages that read from the database.

### `@inject` instead of constructor injection
A controller asked for its services in its constructor. A component declares them at the top:
`@inject IBillingService Billing`. That becomes a property that Blazor fills from the same DI container, with the same
lifetimes: a scoped service is shared by everything in one request.

### `OnInitializedAsync`: the component's "action"
The code that was in the action method (check the role, load the data) is in `OnInitializedAsync`. It runs once, when the
component starts (the first render happens as soon as it awaits something; see step 6). In static rendering Blazor sends the HTML only once every component has finished it, so the page
never shows half-loaded. What the view model carried (the statements, today's date) is now the component's own fields,
and the markup reads them directly. `return RedirectToAction("Index", "Home")` became `Navigation.NavigateTo("/")`
(see step 4).

### Who is signed in: the cascading authentication state
`services.AddCascadingAuthenticationState()` (in `Extensions/ServiceCollectionExtensions.cs`) hands every component:
```csharp
[CascadingParameter] private Task<AuthenticationState> AuthenticationState { get; set; } = default!;
…
string userId = (await AuthenticationState).User.UserId();
```
In a controller this was `User`. Earlier steps read `HttpContext.User` from the cascaded `HttpContext`, which works in
static rendering only. The authentication state also works in the interactive islands (step 18 on), where there is no
`HttpContext`, so personal pages use it from now on.

### `[SupplyParameterFromQuery]`
The plan put it in this step, but neither page reads the query string, so it isn't used here. Step 4's `returnUrl` is
the example: a property marked `[SupplyParameterFromQuery]` is filled from `?name=…`, like an action's parameter was.

### The trap: components load at the same time, and a DbContext can't
Against SQL Server, about one request in five failed with "A second operation was started on this context instance".
The navigation in the layout (`MainNav`) queries the roles and the unread count, and the page queries its data. Blazor
doesn't wait for one component's `OnInitializedAsync` before starting the next: when `MainNav` awaits its query, Blazor
moves on and starts the page, which uses the same scoped `DbContext` while the first query is still running. MVC never
met this, because the action finished before the view and its view components ran. The tests didn't catch it:
in-memory SQLite completes every query synchronously, so nothing ever overlaps. Only the browser check against LocalDB
showed it.

The fix: `MainNav` now `@inherits OwningComponentBase`. That gives the component its own DI scope, and it resolves its
services from `ScopedServices`, so it gets its own `DbContext`. The rule from here on is that a component in a layout
that loads data gets its own scope, and the page keeps the request's one. The admin sidebar (step 9) will need the same.

One visible side effect: in MVC, opening Notifications marked them read before the navigation was drawn, so the bell
showed no count on that page. Now both load together, so `MainNav` simply shows no count on the Notifications page.
The test asserts it.

### Links from MVC views
`asp-controller="MyPayments"` in an MVC view doesn't fail when the controller is gone: it quietly renders an empty
`href`. The Home page and the MVC navigation now link to `/payments` and `/notifications` directly. When a page moves,
search the MVC views for links to its controller.

**Try it:** sign in as Eleftheria (overdue fees) and open Payments; as Giorgos, open the bell; as Nikos (admin only),
type `/payments` and land Home.

---

## 6. Home: partials become child components

**What moved:** Home (`/`) became `Components/Pages/Home.razor`. `HomeController` and `Views/Home` are gone. The
partials `_YourRequests`, `_RequestStatus` and `_RoleBadge` became `YourRequests.razor`, `RequestStatus.razor` and
`RoleBadge.razor` in `Components/Shared/`. The MVC `_RoleBadge` stays until Members moves (step 9).

### A partial was a view with a model; a child component has parameters
`<partial name="_RoleBadge" model="membership.Role" />` handed a partial one object, its `@model`. A component
declares what it takes as properties marked `[Parameter]`, and the parent sets them like HTML attributes:
```razor
<RoleBadge Role="membership.Role" />
<RequestStatus Rejected="request.Status == OrganizationStatus.Rejected" Reason="@request.RejectionReason"
               WaitingText="Under review" />
```
- **Named instead of packed.** `_RequestStatus` took a tuple, `(bool, string?, string)`, read as `Model.Item1`-style
  fields. The component has three named parameters, so each call says what it means.
- **Only what it needs.** `_YourRequests` took the whole `HomeViewModel`. `YourRequests` takes just the two lists it
  shows, so it can sit on any page that has those lists.
- **`[EditorRequired]`** makes the compiler warn when a parent forgets a parameter (`RZ2012`). A partial with a
  missing model failed only at run time.
- **Types are checked.** A wrong type in a parameter is a build error. A wrong `model=` for a partial failed when the
  page ran.
- **A component is a class.** `RoleBadge.razor` compiles to `class RoleBadge : ComponentBase`, which is why its tag is
  `<RoleBadge>` with a capital letter, and why `_Imports.razor` needs `@using SecretariArt.Components.Shared` (already
  there). Partials were found by file name at run time.

The page's own state is still `HomeViewModel`: its derived properties (`IsNewcomer`, `ActiveOrganizations`,
`HasRequests`) are the page's rules. Blazor doesn't need a view model, but a class like this is a fine place for rules
that only depend on the data.

### The first render happens before the data is there
`OnInitializedAsync` loads the data, but Blazor renders the component once as soon as that method first awaits
something. So the markup must cope with `model == null`, which is why the page begins with
`@if (model == null) { return; }`. In static rendering that first render never reaches the browser: the response waits
until every component has finished. In an interactive component (from step 18) it is visible, and that's where a
"Loading…" goes. Notifications and My payments avoided the question by starting with empty lists.

`return;` in the markup, after the welcome, works as it did in the MVC view: the rest of the page isn't rendered.

### A Blazor page posting to an MVC action
"Approve" on Home is still answered by the MVC `AdministrationController` (it moves in step 9b). The page writes a plain
form, not an `EditForm`:
```razor
<form action="admin/@request.OrganizationId/members/@request.Id/approve?returnUrl=%2F" method="post">
    <AntiforgeryToken />
    <button class="btn btn-primary">Approve</button>
</form>
```
`<AntiforgeryToken />` writes the same `__RequestVerificationToken` hidden field that MVC's form tag helper added, and
MVC's anti-forgery filter accepts it. Blazor intercepts a form post only when asked to (`data-enhance` on a form, or `Enhance` on an
`EditForm`; we use neither). So this is an ordinary browser post, MVC redirects to `/`, and the Blazor Home shows
the "now a student here" message from TempData (step 4's `FlashMessages`). The test is
`AnAdmin_ApprovesAJoinRequestFromHome_AndComesBackHome`.

### Links: relative, against `<base href="/">`
The Blazor pages write `href="admin/3/members"`, not `href="/admin/3/members"`. `App.razor` sets `<base href="/" />`,
so the browser resolves them from the site's root. It's Blazor's convention, and it means the app could later live
under a sub-path by changing one tag. MVC's tag helpers wrote absolute paths, and some tests looked for
`href="/schedule"`. A "does not contain" check for that string would now pass whatever the page showed, so those tests
look for the relative form.

*Later (30 Nov, QA finding B1):* the base tag applies to **every** relative link, including a bare `href="#content"`.
That resolves to `/#content`, which is Home: the "Skip to content" link on every Blazor page opened Home. Same-page
links must carry the page's own address (`MainLayout` builds `/account/profile#content` from the request). Only `#…`
and `?…` links are affected.

### MVC can't link to a page it doesn't know
`RedirectToAction("Index", "Home")` and `asp-controller="Home"` both need a Home *controller*. Without one, the tag
helper quietly writes `href=""` and the redirect throws. The MVC code that pointed Home now says `Redirect("/")` and
`href="/"`. Same lesson as step 5: when a page moves, search MVC for its controller's name.

### Deferred: the join-request row
The plan said to share the join-request row with Members. The two rows differ (Members shows the email, phone,
Reject and a "turned down before" note), so a shared component now would guess at a shape. Step 9 looked again with both
pages in Blazor: the rows still differ in what they show and do, so they stay two pieces of markup.

**Try it:** sign in as a new account to see the welcome and join with `ATHENS26`; then sign in as Eleni and approve the
request from "Needs your attention".

---

## 7. Joining, requesting an organisation, and the platform pages

**What moved:** `join`, `join/{code}`, `organizations/request` and the three platform pages became components in
`Components/Pages/Organizations/` and `Components/Pages/Platform/`. `OrganizationsController`, `PlatformController`
and their views are gone. The rejection form became `Components/Shared/RejectForm.razor`. The MVC `Reject.cshtml` stays
for Members until step 9b.

### Authorisation on pages: `[Authorize(Roles = …)]`, for a whole folder
`PlatformController` had `[Authorize(Roles = Policies.PlatformAdminRole)]` on the class, so every action needed the
role. The Blazor version is one line in `Components/Pages/Platform/_Imports.razor`:
```razor
@attribute [Authorize(Roles = Policies.PlatformAdminRole)]
```
An `_Imports.razor` applies to every component in its folder and below, so all three platform pages get the attribute.
Static pages are ordinary endpoints, so the authorisation middleware checks it before the component runs, exactly as for
a controller. Anyone else lands on the access-denied page.

### `[AllowAnonymous]` belongs to a page, not to a route
`/join/{code}` must let signed-out visitors in (they are sent to register first). `/join` must not. One component can
have several `@page` lines, but its attributes apply to all of them. So they are two pages, `Join.razor` and
`JoinWithCode.razor`, and both render the same `<JoinForm>` component. Each page takes its own form's post, so the
invite link posts back to `/join/{code}` and still knows which organisation it names.

### Route parameters and constraints
`@page "/join/{Code}"` fills `[Parameter] public string Code`, as `{code}` filled the action's argument.
`@page "/platform/organizations/{Id:int}/reject"` has a constraint, as in MVC: `/platform/organizations/abc/reject`
matches no page, so it's a 404.

### Query strings and enums
`?status=Rejected` on All organisations: `[SupplyParameterFromQuery]` binds strings, numbers, dates, Guids and bools,
**but not enums**. So the page takes the text and parses it with `Enum.TryParse`. An unknown value shows everything, as
MVC's binding did.

### A reusable form with a callback: `EventCallback`
`RejectForm` asks for the reason and refuses to go on without one. It doesn't know *what* is being rejected: the page
passes the heading, details and Cancel link as parameters, plus what to do with the reason:
```razor
<RejectForm Heading="…" Details="…" CancelUrl="platform/organizations" OnReject="RejectAsync" />
```
`[Parameter] public EventCallback<string> OnReject` is how a child calls its parent. The form validates, then runs
`OnReject.InvokeAsync(reason)`, which runs the page's `RejectAsync(string reason)`. MVC shared the view but each
controller had its own POST action; here the form is shared and each page supplies only the decision. Members (step 9b)
will use it with its own `OnReject`.

### Many buttons, one form: Approve on the waiting list
MVC had a form per row, each posting to `/platform/organizations/{id}/approve`. In Blazor a form posts back to its page,
and Blazor then renders the page again and runs the handler of *the form with the posted name*. A form per row
(`approve-12`, `approve-13`, …) would break when a request disappears between showing and clicking: no row, so no form
with that name, so an error page. Instead the page has one form that is always there:
```razor
<form id="approve" method="post" @formname="approve" @onsubmit="ApproveAsync"><AntiforgeryToken /></form>
…
<button type="submit" form="approve" name="ApproveId" value="@organization.Id">Approve</button>
```
The `form="approve"` attribute lets a button outside a form submit it, and the button sends its own `name=value`.
`[SupplyParameterFromForm(FormName = "approve")] int? ApproveId` receives it. A made-up or already-decided id gets the
service's answer ("We couldn't find that request.") rather than an error. The test is
`ApprovingAnUnknownOrDecidedRequest_ChangesNothing_AndSaysSo`. Note that `@formname` and `@onsubmit` work on a plain
`<form>` too, for forms without a model to validate.

The address the form posts to changed (`/platform/organizations`, not `…/{id}/approve`). Page addresses didn't change.

### Input components for choices
- **Radio buttons:** `<InputRadioGroup TValue="MembershipRole?" @bind-Value="Input.Role">` with an
  `<InputRadio TValue="MembershipRole?" Value="MembershipRole.Student" />` per choice: one field, `Input.Role`. The
  `TValue`s must match exactly: a nullable group with non-nullable radios fails when the page runs.
- **Select:** `<InputSelect @bind-Value="Input.Type">` with an empty `<option value="">` for a nullable enum: "Choose…"
  binds to null, and `[Required]` refuses it.
- **Text area:** `<InputTextArea>`, used for the reason.

### Things outside the pages that had to change
- **Rate limits** (`Extensions/RateLimiting.cs`). The invite-code limit counts GETs on purpose, since `/join/{code}`
  links are how codes would be guessed. The empty Join page (`/join`) is now the same endpoint as its post, so the
  policy counts a GET only when the route has a `code`. The test opens `/join` four times under a limit of two.
- **`Url.Action` can't name a Blazor page.** The Members page built the invite link with
  `Url.Action("JoinWithCode", "Organizations")`. With the controller gone that returns null, and the link would have
  quietly disappeared. It's written out now, and a test checks the link is on the page.
- **Redirects are absolute.** The signed-out invite link redirects to `http://host/account/register?returnUrl=…`
  (`NavigateTo`), where MVC wrote a path. The test compares `PathAndQuery`.

### Enhanced navigation, seen from a test script
Links on Blazor pages are followed by `blazor.web.js`: it fetches the next page and patches the DOM, rather than the
browser loading a whole new page. The address bar changes before the new content arrives. A browser script that
reads the page as soon as the URL changes may read the old heading, so wait for the content you expect. People don't
notice; it's simply faster.

*Later (30 Nov, QA finding B3): switched off for now.* A swap only works when the next page is a Blazor page. Clicking
from a Blazor page to an MVC page (Schedule, Administration) made Blazor fetch the page, find it wasn't one of its
own, log "Enhanced navigation failed … Falling back to full page load" and load it again: every such click rendered
the page twice. That ran billing twice on the Books and counted twice against rate limits. `App.razor` now has
`<body data-enhance-nav="false">`: every link is an ordinary page load, as on the MVC site. It comes back in step 17,
when no MVC page is left. (Marking only the links that lead to MVC pages would also work, but that set changes in every
step, and a missed link fails silently.)

**Try it:** as Giorgos, open `/join` and send the empty form, then `/join/patras26`. Sign out and open `/join/ATHENS26`.
As the platform admin, register a request from another account, then reject it without a reason, and with one.

---

## 8. My account: two forms on one page

**What moved:** `/account/profile` became `Components/Pages/Account/MyAccount.razor`. `ProfileController`, its view and
`AccountPageViewModel` are gone. The page has two forms, "Your details" and "Change password".

### Each form names its model: `[SupplyParameterFromForm(FormName = …)]`
```csharp
[SupplyParameterFromForm(FormName = "profile")]  private ProfileViewModel? Profile { get; set; }
[SupplyParameterFromForm(FormName = "password")] private ChangePasswordViewModel? Password { get; set; }
```
and in the markup `<EditForm Model="Profile" FormName="profile" …>` and `<EditForm EditContext="passwordContext"
FormName="password" …>`. On a post, the hidden `_handler` field says which form was sent. Blazor fills only the
property with that `FormName` and runs only that form's `OnValidSubmit`. The other property stays null, so
`OnInitializedAsync` fills it from the database:
```csharp
Profile ??= new ProfileViewModel { FirstName = user.FirstName, … };   // posted values win; otherwise what's stored
Password ??= new ChangePasswordViewModel();
```
So when the password form is refused, the details form still shows the stored name, and the other way round. MVC did
this with two actions and `[Bind(Prefix = "Profile")]` to read the prefixed fields. Here the prefix comes free.

### Field names come from the property's name
The fields are `Profile.FirstName` and `Password.NewPassword` because the properties are called `Profile` and
`Password`, the same names as the MVC page's prefixes, so the field names in the tests stayed. What the tests do add is
`["_handler"] = "profile"` or `"password"`: both forms post to the same address, so that hidden field is what picks
the form, and the password form now posts to `/account/profile`. That's also why the file isn't
`Profile.razor`: a component compiles to a class named after its file, and a class `Profile` can't have a member
called `Profile` (CS0542).

### One address for both forms
MVC posted the password form to `/account/profile/password`; a refused change left that address in the bar, and the
A2 fix made a GET there redirect. Both Blazor forms post back to `/account/profile`, so the problem can't happen. The
old address stays as a one-line redirect (`MapGet` in `Extensions/AccountEndpoints.cs`) for old links.

### The first render, and why the success path redirects
The user loads in `OnInitializedAsync`, so the markup starts with `@if (user == null) { return; }`: `EditForm`
refuses a null model (step 6 explains the first render). After a successful save, `RefreshSignInAsync` writes a new
cookie with the new name, but this request is still signed in with the old one. So the page redirects to itself
(`NavigateTo`, with a flash message), and the menu shows the new name on that next request.

### The same password rule
Both forms reuse step 4's lessons: Identity's errors go into a `ValidationMessageStore` (the wrong current password
lands under "Current password"), and all three password fields are emptied before a refused form is shown again. The
test `MyAccount_ChangesThePassword_OnlyWithTheCurrentOne` checks that neither typed password is in the page.

**Try it:** as Giorgos, open My account, post the password form with a wrong current password, and see that your
details are untouched. View the source for the two `_handler` values.

---

## 9. The admin area: a nested layout, sections, and Members

**What moved:** `/admin` (the chooser) and `/admin/{organizationId}/members` became `Components/Pages/AdminIndex.razor`
and `Components/Pages/Admin/Members.razor`, with a Blazor admin layout around them. Members' three actions (Approve,
Reject, a new invite code) are still MVC actions: the page posts to them with plain forms. They move in step 9b. The
other admin tabs are still MVC pages with the MVC admin layout.

### Layouts nest (`Components/Layout/AdminLayout.razor`)
`AdminLayout` is a layout with a layout: `@layout MainLayout` at its top, just as `_AdminLayout.cshtml` set
`Layout = "_Layout"`. A page in `Pages/Admin` gets the sidebar and heading from `AdminLayout`, and the navigation bar
around that from `MainLayout`. Pages pick it through the folder's `_Imports.razor` (`@layout AdminLayout`), which also
carries the `OrganizationAdmin` policy for every page in the folder (as the Platform folder does, step 7).

### `/admin` lives outside that folder
The policy reads `{organizationId}` from the address. `/admin` has none, so the policy would refuse everyone, admins
included, and the page would still answer 200: nothing would look broken. So `AdminIndex.razor` sits in `Pages/`,
needs only a signed-in person, and checks who runs what itself. MVC answered "you run none" with `Forbid()`, which the
cookie sign-in turns into a redirect to the no-access page; the component does that redirect directly.

### Sections: how a page fills part of its layout (`SectionOutlet` / `SectionContent`)
The heading, the line under it and Members' invite bar belong to the page, but they sit in the layout. MVC passed
them up with `ViewData["Heading"]`, `ViewData["Intro"]` and `@section HeadingAside { … }`. Blazor's equivalent is
sections:
```razor
@* AdminLayout.razor *@                       @* Members.razor, through AdminHeading *@
<h1><SectionOutlet SectionName="admin-title" /></h1>     <SectionContent SectionName="admin-title">Members</SectionContent>
```
Whatever a page puts in a `SectionContent` is rendered at the `SectionOutlet` with the same name, wherever the outlet
is. `Components/Shared/AdminHeading.razor` wraps the three, so a page writes one line:
`<AdminHeading Title="Members" Intro="…">invite bar</AdminHeading>`. The child content (`RenderFragment ChildContent`,
whatever is written between the tags) is the aside.

### A base class for the pages: `OrganizationPage`
`Components/Pages/Admin/OrganizationPage.cs` is a plain C# class deriving from `ComponentBase`. A page uses it with
`@inherits OrganizationPage`. It takes `[Parameter] int OrganizationId` from the route, loads the organisation, then
calls the page's `LoadAsync()`. It plays the part of `OrganizationAdminController`, the MVC tabs' base class.
`OnInitializedAsync` is `sealed`, so a page can't skip the loading by mistake; it overrides `LoadAsync` instead.

### The sidebar and the switcher read the database: their own scope again
`AdminSidebar` (the pending count) and `OrgSwitcher` (the organisations you run) query the database from the layout,
so like `MainNav` (step 5) they inherit `OwningComponentBase` and use `ScopedServices`. That gives each its own
`DbContext`, apart from the page's. Thirty loads of Members in a row against SQL Server showed no "second operation"
error. The sidebar marks the current section with `NavLink`, from the address; the MVC version was told the section
through `ViewData["AdminTab"]`.

The layout decides "this is an admin page" from the address, `/admin/{id}/…`, and not from a route value alone: the
teacher's check-in list (`/schedule/check-ins/{organizationId}/…`) has an organisation id too. On admin pages it shows
the switcher, and the skip link goes to `#admin-content`, past the sidebar.

### MVC links name addresses now
The MVC sidebar, switcher and two other views linked to Members with `asp-controller="Administration"
asp-action="Members"`. With that action gone, the tag helper would quietly write `href=""`. `AdminSections` now gives
every section's address (`/admin/{id}/{key}`), and the MVC views use it. MVC's `RedirectToAction(nameof(Members))` in
the remaining actions became `Redirect("/admin/{id}/members")`.

### Page scripts in `site.js`, listening on the document
Copy invite link, the role and search filter of the people list, and "scroll the current section into view" on a
phone moved from inline scripts to `wwwroot/js/site.js`. They listen on `document` (`e.target.closest('.invite-copy')`),
not on the elements themselves. That way they work on any page that has those elements, however the page was loaded.

**Try it:** as Eleni, open Administration: you land on Members with the sidebar and switcher. Filter the people,
search with and without accents, and press Tab then Enter: the skip link lands past the sidebar.

---

## 9b. Members' actions: an endpoint, a page and a form

**What moved:** Members' three actions left MVC, and `AdministrationController` and `Views/Shared/Reject.cshtml` are
gone. Each action took a different shape, chosen by what it needs.

### Approve: an endpoint, because two pages use it and neither owns it
Approve has no page: it's a button on Members and on Home's "Needs your attention", and Home's version must come back
to Home. A form handler belongs to the page that renders the form, so neither page is the right home. It's an
endpoint at the address the MVC action had (`Extensions/MemberEndpoints.cs`):
```csharp
app.MapPost("/admin/{organizationId:int}/members/{membershipId:int}/approve", async (…) => …)
   .RequireAuthorization(Policies.OrganizationAdmin)   // the same policy as the admin pages
   .RequireAntiforgeryToken();                         // ours: Extensions/AntiforgeryEndpoints.cs
```
- `RequireAuthorization` puts the policy on the endpoint. `OrganizationAdminHandler` reads `{organizationId}` from
  this address exactly as it does for the pages.
- **The anti-forgery trap from step 4, made hard to repeat.** Marking an endpoint "needs a token" makes
  `UseAntiforgery` check it, but only records the result: a plain endpoint must refuse a bad token itself. Sign-out did
  that by hand. Now `RequireAntiforgeryToken()` adds the mark and an *endpoint filter* that answers 400 together, so
  the two can't be separated. Sign-out uses it too.
- **A test that can fail.** Every other test posts with a token, so none of them would notice a missing check.
  `Approve_WithoutTheFormsToken_IsRefused_AndChangesNothing` posts without one and expects 400 with the request still
  waiting. To be sure it isn't vacuous, I removed the check once: the test failed (the approve went through), then
  passed with the check back.

### Reject: a page, reusing `RejectForm`
`Pages/Admin/MemberReject.razor` is the platform's reject page again (step 7) with a different `OnReject`:
`RejectForm` asks for the reason, and the page rejects. The MVC page had no sidebar. This one is in the admin folder,
so it gets `AdminLayout`, and that's also what makes the skip link right: the main layout recognises admin addresses
and skips to `#admin-content`, which only `AdminLayout` has. So that the heading isn't shown twice, `RejectForm` got
`ShowHeading="false"` and the page passes its heading to `<AdminHeading>`.

### A new invite code: a form without a model, inside a section
The button sits in the heading's aside, which the page hands to the layout through `<AdminHeading>`, a
`SectionContent`. It's a plain form, as on the platform's waiting list (step 7):
```razor
<form method="post" @formname="invite-code" @onsubmit="NewInviteCodeAsync">
    <AntiforgeryToken />
    <button …>
</form>
```
The form is rendered where the `SectionOutlet` is, but it still belongs to the page: posting it runs the page's
`NewInviteCodeAsync`. The tests post it with `["_handler"] = "invite-code"`.

### The cross-school test, made strict
`An_admin_cannot_reach_another_organisation_through_a_form_field` posts Athens' invite-code form with an extra
`organizationId` naming Patras. "Patras's code is unchanged" alone would also pass if the post were simply broken.
So the test checks that it lands on the no-access page, which only the policy sends you to, and that neither code
changed. The working case, where a new code takes effect, is tested on a fresh organisation, so the demo codes
`ATHENS26` and `PATRAS26` stay as they are.

**Try it:** with a join request waiting, approve it from Home (you come back Home) and reject another from Members
(the reject page has the sidebar). Making a new invite code asks first.

## 10. Classrooms and Bundles: one page for "new" and "edit"

**What moved:** the Classrooms and Bundles tabs, each with its add/edit form and Delete buttons, became four components
in `Components/Pages/Admin/`: `Classrooms.razor`, `ClassroomEdit.razor`, `Bundles.razor` and `BundleEdit.razor`.
`ClassroomsController`, `BundlesController` and their four views are gone. The addresses are the same.

### One component, two addresses
MVC had two actions per form, `Create` and `Edit`, and both rendered the same `Edit.cshtml`. A component can claim
several addresses, one `@page` line each:
```razor
@page "/admin/{OrganizationId:int}/classrooms/new"
@page "/admin/{OrganizationId:int}/classrooms/{ClassroomId:int}/edit"
...
[Parameter] public int? ClassroomId { get; set; }
```
On `.../new` the route has no `ClassroomId`, so the parameter stays `null`. The page asks "is there an id?" to choose
the heading ("Add a classroom" / "Edit Main stage"), the button ("Add classroom" / "Save") and the service call
(`CreateAsync` / `UpdateAsync`).

**The id comes from the address, never from the form.** The MVC view model had an `Id` property marked
`[ValidateNever]`, and the controller overwrote it from the route. The form model is filled from whatever is posted,
so it shouldn't carry anything the person mustn't choose. `Id` is gone from `ClassroomViewModel` and `BundleViewModel`.
The same goes for the list of courses to tick (`AvailableCourses`): it's a field of the page now, not part of the
model, so the form binding never tries to fill it from the post.

### Loading the form: `Input ??= ...`
`[SupplyParameterFromForm] Input` is filled by Blazor when the form is posted. On a plain GET it's `null`, and
`LoadAsync` fills it: a blank model for "new", or `ClassroomViewModel.From(classroom)` for "edit". On a post, `??=`
keeps what was typed, so a refused form comes back as the person left it.

### A 404 from a component: `NavigationManager.NotFound()`
Another school's room, or a deleted one, must answer 404 with the friendly page, as `return NotFound()` did. In .NET
10 a component calls `Navigation.NotFound()`. In static rendering that sets the status code before anything is sent,
and the status-code middleware re-executes `/error/404` (step 1). The existing test
(`ErrorPages_ShowTheFriendlyPage_ForVisitorsAndSignedInPeople`) didn't change and still passes.

### Refusals from the service
Validation attributes give messages next to the fields (`<ValidationMessage>`). A service refusal is different: "There's
already a classroom called Main stage." MVC put it in `ModelState` and showed the summary. Here the page keeps it in
a field (`error`) and shows it above the form. Not redirecting means the typed values stay.

### A list of checkboxes
Room features and a bundle's courses are "tick any number". Blazor has `InputCheckbox` for a single true/false box,
but nothing for "several boxes, one list". So these are plain inputs, all with the same name:
```razor
<input type="checkbox" name="Input.Features" value="@feature" checked="@Input.Features.Contains(feature)" />
```
The browser sends `Input.Features=Piano&Input.Features=Mirrors`, and the form binding collects them into the
`List<RoomFeatures>`.

**The trap:** with no box ticked, the browser sends no `Input.Features` at all, and the list came back `null`, not
empty. The page then crashed with a NullReferenceException (a 500), whether you unticked every feature or saved a
bundle with no course. A new test found it. The fix is in the view models: the setter turns `null` into an empty list,
using C# 14's `field` keyword:
```csharp
public List<RoomFeatures> Features { get; set => field = value ?? []; } = [];
```
`MinLength(1)` on `CourseIds` then says "Choose at least one course." as before. Courses and Rules have lists like
this too (steps 11 and 13).

### Delete: one form, a button per row, a confirmation per button
This is the platform page's pattern (step 7): one always-present `<form id="delete" @formname="delete">`, and each
row's button posts it with its own id (`form="delete" name="DeleteId" value="@classroom.Id"`). The service looks the
id up within this organisation, so another school's id gets "We couldn't find that classroom."

MVC put `data-confirm` on each row's form. There's one form now, so each button carries its own text, and `site.js`
reads it from the button that sent the form: `e.submitter?.dataset.confirm ?? e.target.dataset.confirm`. The dialog
still names what will go ("Delete Studio 2?").

### Tests
- The classroom form fields are `Input.*` now, plus `_handler` naming the form.
- `SubmitFormPairsAsync` (`SecretariArtFactory.cs`) posts a name several times. A dictionary can't hold two
  `Input.Features`, and posting just one would never show whether the list binds.
- New tests: a room added with two features, edited down to none, refused for a duplicate name, then deleted. A bundle
  refused with no course, added with two, edited to one, then deleted. Another school's bundle is a 404.
- MVC links: `Views/Enrolments/Student.cshtml` linked to the Bundles tab with `asp-controller`. MVC can't name a Blazor
  page and would render `href=""`, so it's a plain address now.

**Try it:** add a classroom with a piano and mirrors, edit it and untick both, then delete it (cancel the
confirmation once). Try deleting Main stage: it's in the timetable, so you get a message instead. Make a bundle
without ticking a course.

## 11. Courses: a page with four kinds of form

**What moved:** the Courses tab became four components in `Components/Pages/Admin/`: `Courses.razor` (the list),
`CourseEdit.razor` (new and edit), `CourseDetails.razor` (one course, its groups and students) and `GroupEdit.razor`
(new and edit group). "Add students" became an endpoint (`Extensions/CourseEndpoints.cs`). `CoursesController` and its
four views are gone. The addresses are the same.

### Two addresses with different ids (`GroupEdit.razor`)
```razor
@page "/admin/{OrganizationId:int}/courses/{CourseId:int}/groups/new"
@page "/admin/{OrganizationId:int}/courses/groups/{GroupId:int}/edit"
```
Step 10's pages had one optional id. Here "new" names the course and "edit" names the group, so the component has two
nullable parameters and exactly one of them is set. For "edit" the course comes from the group. Either way, a course
or group of another school is a 404.

### Choosing a form for each action
The course page has four actions, and each uses the form that fits it:

| Action | How | Why |
|---|---|---|
| Delete the course | a page form, `@formname="delete-course"` | one per page, nothing to choose |
| Delete a group | one page form, a button per group (`form="delete-group" name="DeleteGroupId"`) | step 10's pattern: the form is always there, so a group already deleted gets "couldn't find" |
| Add students | a form per group posting to an endpoint | see below |
| Remove a student | the MVC enrolments action, for now | it belongs to Enrolments (step 12); `returnUrl` brings you back to the group |

**Why "Add students" is an endpoint.** Each group has its own list of checkboxes:
- One shared form would mix the ticks of every group.
- A page form per group would need a name per group (`add-students-12`). If someone deleted the group in another
  tab, the post would name a form that no longer exists, and Blazor would answer with an error page.

An endpoint at the old address (`/admin/{organizationId}/courses/groups/{groupId}/students`) avoids both. It uses
the same `.RequireAuthorization(OrganizationAdmin)` and `.RequireAntiforgeryToken()` as approve (step 9b). It reads the
ticked `StudentIds` from the form, and the service answers "Tick the students to add." when there are none.

### Attributes Razor components can't parse
The MVC delete button had this attribute:
```razor
data-confirm="Delete @course.Name@(groupCount > 0 ? $", with its {…}" : "")?@OffTimetable(…) This can't be undone."
```
That's text and several expressions, with quotes inside the expressions. MVC views accept it, but the component
compiler stops with "Unexpected token". The text is now built in C#, in `DeleteCourseConfirmation()` and
`DeleteGroupConfirmation(group)`, and the attribute is just `data-confirm="@DeleteCourseConfirmation()"`. It's easier
to read too.

### The student filter moves to `site.js`
The details view had its own inline script for "Filter by name". Like the people filter (step 9), it now sits in
`site.js`, listening on the document and using the same accent-insensitive key (`peopleKey`). Inline scripts on
Blazor pages don't run again after enhanced navigation, so this matters in step 17.

### View models: only what the form posts
Like step 10: `CourseViewModel` lost `Id`, `AvailableTeachers` and `Rules`, and `GroupViewModel` lost `Id`, `Course`,
`CourseTeachers` and `Enrolled`. Those are now fields of the page. `RequiredFeatures` and `TeacherIds` got the
never-null setter. `CourseDetailsViewModel` and `AddStudentsViewModel` are gone.

### Tests
- The course and group forms post `Input.*` with `_handler` ("course", "group").
- `ACoursesPage_RunsItsGroups_ThroughTheForms` runs the whole page on a fresh course:
  - two room needs, edited down to none;
  - groups A and B, with the next free letter suggested;
  - adding students: none ticked is refused, two are added;
  - removing one, back to the group's address;
  - deleting group B, then the course.
- `AddingStudents_NeedsTheFormsToken_AndStaysInTheOrganisation` has three cases:
  - Without the form's token: 400. I removed the check once and the test failed, then passed with it back.
  - Patras's admin through his own address: "couldn't find that group".
  - Patras's admin through Athens' address: the no-access page.
  - In every case the group's enrolments are unchanged.
- The skip-link test used Courses as its example MVC admin page. It now uses Enrolments, and also checks the Blazor
  admin skip link on Courses.

**Also fixed:** on a Tuesday, Dimitra's Home shows her clashing classes under "Today" in Bootstrap's red on a pink row,
which is about 4:1 contrast (axe wants 4.5:1). The crawl only found it because it ran on a Tuesday. `site.css` now
uses the timetable's darker red there.

**Try it:** add a course with a room need and a teacher, then add two groups (the second suggests "B"). Add students
to A and use the name filter. Remove one: you come back to group A. Delete group B, then the course: each
confirmation says what goes with it.

## 12. Enrolments: a search in the address, and an endpoint two pages share

**What moved:** the Enrolments tab became `Components/Pages/Admin/Enrolments.razor` (every student, with a search) and
`EnrolmentStudent.razor` (one student's courses, with two enrol forms). "Remove" became an endpoint
(`Extensions/EnrolmentEndpoints.cs`). `EnrolmentsController` and its two views are gone, along with
`EnrolInGroupViewModel` and `EnrolInBundleViewModel`. The addresses are the same.

### A GET form and `[SupplyParameterFromQuery]`
The search box is an ordinary `<form method="get">`. The browser puts what you typed in the address,
`/admin/1/enrolments?search=stavros`, and the page reads it:
```csharp
[SupplyParameterFromQuery] public string? Search { get; set; }
```
The property's name matches the input's name (`search`, ignoring case). This is a different thing from
`[SupplyParameterFromForm]`. A GET form changes nothing, so it needs no anti-forgery token or `@formname`, and the
result is an address you can bookmark or share. The form names its `action` (`admin/1/enrolments`), because with
`<base href="/">` a relative address is read from the site's root (the skip-link lesson, QA B1).

### Small forms bound field by field
The two enrol forms are model-free forms of the page (`@formname="group"` and `@formname="bundle"`). Each posted field
binds to its own property, filled only when its own form was sent:
```csharp
[SupplyParameterFromForm(FormName = "group")]  private int? GroupId { get; set; }
[SupplyParameterFromForm(FormName = "bundle")] private int? BundleId { get; set; }
[SupplyParameterFromForm(FormName = "bundle")] private string? PreferredGroup { get; set; }
```
The field names are the MVC ones (`GroupId`, `BundleId`, `PreferredGroup`), so the tests only had to add `_handler`.
Two one-field view models existed only to carry these, and they're gone. The selects are `required`, so the browser
stops an empty submit. If one gets through anyway, the page says "Choose a course and group." as MVC did.

### Remove: one endpoint, two pages, `returnUrl`
A student's page and a course's page both take a student off a course, and each wants you back where you were. So
remove is an endpoint at the MVC address, `/admin/{organizationId}/enrolments/{enrolmentId}/remove`, like approve
(step 9b), with the same `RequireAuthorization(OrganizationAdmin)` and `RequireAntiforgeryToken()`. Where to go back to
comes in the query:
- the course page sends `?returnUrl=/admin/1/courses/5#group-12` (back to the group);
- the student page sends its own address.

`LocalUrls.IsLocal` keeps it inside the site. Anything else goes to the Enrolments list.

### The student id is a string
`@page ".../students/{StudentId}"` has no constraint: user ids are GUID strings, and `[Parameter] public string
StudentId`. A student of another school, or no student at all, is a 404 (`Navigation.NotFound()`), as before.

### Tests
- The group form posts to the page with `["_handler"] = "group"`.
- `AStudentsEnrolments_AreSearchedAddedAndRemoved_ThroughTheForms`, on a fresh course and bundle that it deletes
  afterwards:
  - the search, in capitals, keeps the term in the box, and "nobody" says no one matches;
  - "Choose a bundle." when nothing is chosen;
  - Giorgos enrolled through the bundle form;
  - removed again from his page, landing back on it.
- `RemovingAnEnrolment_NeedsTheFormsToken_AndStaysInTheOrganisation`:
  - Without the token: 400. With the check removed once, the test failed; with it back, it passed.
  - Patras's admin through his own address: "couldn't find that enrolment", and the enrolment is still there.
- The skip-link test's MVC example moved again, to Rules.

**Try it:** search for "STAVROS" (capitals are fine) and look at the address. Open him, enrol him in a course he
doesn't take, then remove it. Remove someone from a course's page: you come back to their group there.

## 13. Rules: one big EditForm, with a script beside it
`Components/Pages/Admin/Rules.razor` replaces `RulesController` and `Views/Rules/Edit.cshtml`. Same address,
`/admin/{id}/rules`, and the same form. `RulesViewModel` lost `Saved` and `UpdatedAt`: they aren't form fields, so
the page keeps them in its own fields (`saved`, `updatedAt`), read in `LoadAsync`.

### Every input type in one form
| Field | Component | Renders |
| --- | --- | --- |
| Day starts / ends (`TimeOnly?`) | `<InputDate Type="InputDateType.Time">` | `<input type="time" value="10:00:00">` |
| Term dates (`DateOnly?`) | `<InputDate>` | `<input type="date">` |
| Lengths, counts (`int?`) | `<InputNumber>` | `<input type="number">` |
| Classes start on (`int?`) | `<InputSelect>` | `<select>` |
| Teaching days (`List<TeachingDays>`) | plain checkboxes named `Input.Days` | as in step 10 |

`InputDate` does times too: `Type="InputDateType.Time"` binds a `TimeOnly`. Its value carries seconds
(`10:00:00`); the browser shows just hours and minutes, as before.

### Comparisons between fields: `IValidatableObject`
`DataAnnotationsValidator` also runs `RulesViewModel.Validate` ("The day must end after it starts."). Each result
names its field, so it shows under that field's `<ValidationMessage>`, exactly like a `[Range]` message. What the
service refuses ("The longest session doesn't fit in the teaching day.") comes back in `error`, above the form.

### The summary: the server's first paint, then site.js
"In short" and the day bar are written by the component from `Input`, so they're right on the first paint and after a
refused post, without scripts. The MVC page's inline script moved to `site.js` (`updateRulesSummary`), listening on the
document for `input`/`change` inside `.rules-layout`, with the field names now `Input.X`. The day bar's starting
position is a `style` attribute computed in C# (`DayBarStyle()`). Step 19 replaces the script with a WebAssembly
component that shares one C# summary with the server.

### Tests
- The rules posts are `Input.X`, with `["_handler"] = "rules"`.
- `Rules_AreShownCheckedAndSaved_ThroughTheForm` posts every teaching day as a repeated `Input.Days`
  (`SubmitFormPairsAsync`):
  - the saved times shown as `HH:mm`, the summary, "Last saved";
  - without the form's token: 400, nothing saved. With the check switched off once
    (`[RequireAntiforgeryToken(required: false)]` on the page), the test failed; with it back, it passed;
  - no day ticked: "Choose at least one teaching day.", and the other fields kept as typed;
  - from wide rules, ending the day at noon: saved, and "… classes in the timetable have new problems or notes";
  - Athens' rules put back in a `finally`, so a failing check can't change what the next tests see.
- The skip-link test's MVC example is now Schedule; the nonce test uses Prices (it still has an inline script).

**Try it:** change "Day ends" and watch "In short" and the bar. Untick every day and save: the message is under the
days and everything else is as you left it.

## 14. Schedule and drafts: shared components, one form for many buttons
Four pages in `Components/Pages/Admin/`, at the MVC addresses:
- `Schedule.razor` (`/admin/{id}/schedule`): the grid, the filters, "Add a class", suggestions, the groups.
- `ScheduleEdit.razor` (`.../schedule/{sessionId}/edit`): one class, "Move it" and "Remove from timetable".
- `ScheduleGenerate.razor` (`.../schedule/generate`) and `ScheduleDraft.razor` (`.../schedule/draft`).

Deleted: `ScheduleController`, `TimetableDraftController`, `Views/Schedule`, `Views/TimetableDraft`, the
`_WeekGrid` and `_WeekBlockBody` partials, `ScheduleViewModel` and `GenerateViewModel`. `SessionFormViewModel` keeps
only its four fields.

### Two shared components (`Components/Shared/`)
- **`WeekGrid.razor`** takes a `WeekGridModel` and draws the grid and the phone list. The block's inside, once a
  partial, is a `RenderFragment<WeekBlock>` in the component's `@code`: markup written in C#, used for both the link
  and the plain block. The lanes and hour lines are worked out in `OnParametersSet`, once per grid.
- **`SessionForm.razor`** is the class form, shared by "Add a class" and "Move it". The page owns the model (its
  `[SupplyParameterFromForm(FormName = "add-class")] Input`) and the handler; the component draws an `EditForm` with
  the fields, `FormName` and `OnValidSubmit` given to it. Its parameter is called `Input` too, so the fields are named
  `Input.Day` and so on, which is what the page's binding reads. Moving passes no `Groups`, so there's no group field.

### A Blazor component inside an MVC view
My schedule is still MVC until step 16, and it shows the same grid. Its view renders the component with the
component tag helper:
`<component type="typeof(SecretariArt.Components.Shared.WeekGrid)" render-mode="Static" param-Grid="Model.Grid" />`.
`Static` means plain HTML, no interactivity: exactly what the partial gave. So the grid exists once, and the partials
could go now rather than in step 16.

### String parameters need `@`
`<SessionForm Error="error" />` passed the word "error", not the field. For a parameter of type `string`, an attribute
value is text unless it starts with `@`: `Error="@error"`. Other types (`Input="Input"`, `Rooms="rooms"`) are read as
C#. The tests caught it: the clash message never showed.

### One form, many buttons: the suggestions' Use
Every suggestion had its own little form. In Blazor a page can't have two forms of the same name. So there is one
empty form, `<form id="use-suggestion" @formname="use">`, and each Use button points at it with `form="use-suggestion"`,
as Delete does on Classrooms (step 10). Each button sends its own slot, `name="Use" value="12|Tuesday|18:00|3"`, and
only the pressed button's value is posted. The handler parses it and saves it exactly as the form would. A refusal
shows on the form, filled in with that slot.

### Query strings: an empty field is "", not null
The filter is a GET form, so choosing a room sends `?roomId=1&teacherId=&groupId=`. An empty `int?` binds as null, but
an empty `string?` binds as `""`. The page then looked for "the teacher whose id is empty" and showed an empty grid.
MVC turned `""` into null. Now `Teacher` treats empty as no filter. Found in the browser; the test now asks for the
address the way the form sends it.

### Where the MVC actions went
- Add, Use and Move are forms of their pages. Remove (`.../{id}/delete`) is the "delete" form of the class page.
  Use and Discard of a draft (`.../draft/use`, `.../draft/discard`) are its forms "use" and "discard".
- **Generate** keeps its rate limit: `@attribute [EnableRateLimiting(RateLimitPolicies.Generation)]` on the page.
  Opening it doesn't count; posting does (step 3).
- "Working it out…" moved from an inline script to `site.js`, on any `.generate-form`.
- No draft: the draft page reports it and goes to Generate, as before.

### Another school's class
Nikos posting "delete" to Athens' class through his own address gets **400**, not 404. The page stops at
`Navigation.NotFound()`, so it never draws its "delete" form, and Blazor refuses a post naming a form that isn't on the
page. The handler never runs, and the class is still there.

### Tests
- The schedule posts are `Input.X` with `_handler` "add-class" or "move"; generate is `_handler=generate, Mode=...`;
  discard posts to the draft page with `_handler=discard`.
- `ASuggestedTime_IsUsedWithOneClick_AndTheGridShowsOneGroup`, on a fresh Stage combat group:
  - the Use buttons;
  - "nonsense" is refused;
  - one slot used, landing on Schedule;
  - the grid narrowed to the group, as the filter form sends it;
  - the class removed from its page and the group deleted.
- `GenerationLimitTests`: four GETs are free, two posts pass, the third gets 429.
- `EveryPostForm_CarriesItsOwnAntiforgeryToken` covers Generate and the suggestions' form.
- Proven able to fail: without the rate-limit attribute, and without the "use" form's token, those tests failed; with
  them back, they passed. The filter test failed with the old empty-string behaviour.
- The skip-link test's old-style example page is now Payments.

**Try it:** choose a classroom and press Show, then look at the address. Open "Suggest times" for a group, and view the
source: one form, many buttons. Open a class and try to move it to 03:00.

## 15. Payments: amounts typed as text, a shared roster, an endpoint for many forms
The Payments section is big, so it moves in two parts. **Step 15:** the books, check-ins and a class's roster, prices,
and settings. **Step 15b:** a student's page in the books (charge cards, discounts, a one-off charge), which is still
MVC for now. Five pages in `Components/Pages/Admin/`, at the MVC addresses:
- `PaymentsBooks.razor` (`/admin/{id}/payments`): the money cards, charges or students, the filter and the search.
  Not `Books.razor`: the page's class would have the same name as the service's `Books` record.
- `PaymentsCheckIns.razor` (`.../payments/check-ins`) and `PaymentsRoster.razor` (`.../check-ins/{sessionId}/{date}`).
- `PaymentsPrices.razor` (`.../payments/prices`) and `PaymentsSettings.razor` (`.../payments/settings`).

Deleted: the five views, `_PaymentsNav`, `Views/Shared/_ClassDates.cshtml`, the admin half of `Roster.cshtml`, and
`BooksViewModel`, `CheckInsViewModel`, `ClassDatesModel` and `PaymentFormViewModel`. `PaymentsController` keeps only
the student page's actions until 15b.

### Amounts are text: `MoneyText`
MVC read amounts with a model binder (`DecimalModelBinder`): "12,50" is 12.50, and "1.250" is refused as unclear.
Blazor's form binding has no such hook. So in Blazor the money fields are `string`s, and the page reads them with
`Extensions/MoneyText.cs` (`TryParse(typed, out amount, out unclear)`). The parsing rules moved there unchanged, and
the MVC binder now calls it too. A side effect: a refused form shows back exactly what was typed with no extra work.
MVC needed `ViewData["Typed"]` and a long controller action for that.

### Indexed rows: `Input.Courses[0].Price`
Prices is one form with a row per course and bundle. Blazor's form binding fills `List<CoursePriceRow>` from
`Input.Courses[0].Id`, `Input.Courses[0].Pricing`, … as MVC did from `Courses[0].Id`. Two catches:
- A list with no rows posted (Patras has no bundles) binds to **null**, as the checkbox lists did in step 10. Same fix:
  `{ get; set => field = value ?? []; }`.
- The typed rows are matched to the saved ones **by id**, not by position. A course added in the meantime mustn't move
  the prices onto other rows.

The price box starts disabled for "No price yet". That's written by the server, so it's right before any script runs.
`site.js` only reacts to changes. A disabled field isn't posted, so the course saves with no price.

### "Record payment": one endpoint for many forms
Every unpaid charge on the books has its own little form. They all post to one minimal-API endpoint,
`Extensions/PaymentEndpoints.cs`, at the old address (`.../charges/{chargeId}/payments`), and not to a form of the
page. The books can list dozens of charges, and the same form sits on the student's page. `ReturnUrl` brings the admin
back to the page they were on, with its filter, and only inside the site (`LocalUrls`). The form,
`Components/Shared/RecordPayment.razor`, is plain HTML with its own `<AntiforgeryToken />`. It has no `@formname`
because Blazor doesn't handle it. The student page's MVC partial posts to the same endpoint for now, with a written
`action` and `asp-antiforgery="true"`.

### The roster: a component whose buttons belong to the page
`Components/Shared/Roster.razor` lists who checked in to one class, for the admin now and the teacher in step 16. The
"Didn't come" buttons send `NoShow = "12|true"` to a form *of the page* (`FormId`). That's the step 10 / step 14
pattern: the component doesn't need to know where its buttons post. The date in the address is a `string` parameter,
read with `TryParseExact`, so `/check-ins/12/not-a-date` is a 404 and not an error.

`ClassDates.razor`, the list of dated classes, is shared the same way. My schedule (MVC) renders it with the component
tag helper, as it does the week grid. Its `Link` parameter is a `Func<ClassDate, string>`: each page decides where a
class leads.

### Two forms, one page: Settings
The settings (`FormName="settings"`, `Input.*`) and a new named discount (`FormName="discount"`, `NewDiscount.*`) are
two `EditForm`s. Each has its own `[SupplyParameterFromForm]` model, and `LoadAsync` fills in whichever one wasn't
posted. The property isn't called `Discount`, so it can't be confused with the `Discount` model type. A refused
discount now stays in its form, with what was typed and why. The MVC page lost both on its redirect.

### The first render, again
The books page crashed in the browser but not in the tests. A page renders once *before* `LoadAsync` finishes
(step 6). `books` was still null, and the aborted render then closed a query midway ("The connection is closed"). On
SQLite the query finishes before that first render, so the tests never saw it. Pages whose data can be missing begin
with `@if (books == null) { return; }`.

### Also found in the browser
Two contrast problems that axe hadn't seen before. The crawl doesn't sign in as Nikos, and the overdue column only
shows in the students view:
- the overdue amounts (Bootstrap red on the page background, 4.2:1) now use the darker red from step 11's fix;
- past classes were drawn at 75 % opacity, which put their small grey text below 4.5:1. Now they get a paler card.

### Tests
- Prices post `Input.Courses[0].*`. The settings checkbox is matched by a regex: Blazor writes a bare `checked`.
- `RecordingAPayment_ComesBackToTheBooks_NeedsTheToken_AndStaysInTheOrganisation`:
  - from the filtered books with an unreadable amount: back to the same address, with the message;
  - a `ReturnUrl` to another site is ignored;
  - no token: 400. With `.RequireAntiforgeryToken()` removed once, this failed; with it back, it passed;
  - Nikos through Patras' address: "That charge doesn't exist any more." Through Athens': access denied. No
    payment is saved.
- `TheRoster_…`: a class that hasn't started, a garbled button value, a date that isn't one.
- `Settings_…`: day 31 refused under its field; "1,250" and empty fields refused with what was typed kept.
- The skip-link and nonce tests use a student's page in the books as their MVC example until 15b.

**Try it:** on the books, choose Overdue and record a payment of "12,50,0". You come back to the same filtered page,
with the reason. On Prices, choose "No price yet" and watch the box switch off. On Settings, add a discount of
"1,250".

## 15b. A student's page in the books: the last MVC admin page
`Components/Pages/Admin/PaymentsStudent.razor` (`/admin/{id}/payments/students/{studentId}`) replaces
`PaymentsController` and the rest of `Views/Payments`: `Student`, `_ChargeCard`, `_StudentDiscounts`, `_AddCharge`
and `_RecordPayment`. Each charge is drawn by the new `Components/Shared/ChargeCard.razor`.

With it, **no administration page is MVC any more**, so the MVC admin plumbing goes too: `OrganizationAdminController`,
`_AdminLayout`, `_OrgSwitcher`, the MVC sidebar (its view component and view), `_ValidationScripts`, and
`DecimalModelBinder` with its registration. `AdminSections`, which the Blazor sidebar and switcher use, moved to
`Components/Layout/AdminSections.cs`. The only MVC page left is My schedule (step 16).

### Four kinds of form on one page
| What | How | Why |
| --- | --- | --- |
| A one-off charge, a discount | `EditForm`s "charge" and "discount" (`NewCharge.*`, `GiveDiscount.*`) | one form each; refused, they stay filled in with the problem |
| Remove a payment, remove a discount | one form each ("delete-payment", "remove-discount"), a button per row | step 10's pattern; `ChargeCard` gets the form's id (`DeleteFormId`) |
| Record payment, Change, Waive (per charge) | plain forms posting to endpoints (`PaymentEndpoints.cs`) | each charge's form has its *own fields* (amount, date, reason): one shared form would post them all |

The endpoints are a `MapGroup` (`/admin/{organizationId}/payments/charges/{chargeId}`) with the policy on the group,
and the anti-forgery check on each post. All three come back to the charge on the student's page
(`…/students/{id}#charge-12`), so the page opens where the admin was.

One thing is lost: when Waive was refused, the MVC page opened its form again with the reason typed. Now it says why
at the top. The only refusals left are an empty reason, which the browser already prevents (`required`), and a charge
that was paid or waived meanwhile, where there's nothing to retype.

### The one-off discount fields
The percentage and reason show only for "One-off…". The server writes `hidden` and `required` from
`GiveDiscount.Kind`, so the first paint and a refused post are right without scripts. `site.js` follows the select
after that (WebAssembly from step 21). A refused one-off discount comes back with its fields showing.

### No inline scripts left
The last inline `<script>` blocks were on this page and in `_ValidationScripts`. Every script is now a file:
`site.js`, Bootstrap, Blazor. The CSP nonce and its tag helper no longer have anything to do; step 17 removes them.
The security-headers test now checks that pages *have no* inline script, which the policy would block anyway.

### Tests
- The one-off charge and the discount post to the page with `_handler` "charge" / "discount" and the new field names.
- `ChangingAndWaivingACharge_…`:
  - an unreadable amount comes back to the student's page;
  - Yannis' fee is moved a day and back (in a `finally`);
  - an empty reason is refused;
  - a waive without the token: 400. With the waive's `.RequireAntiforgeryToken()` removed once, this failed; with it
    back, it passed;
  - "delete-payment" with an unknown id: "That payment was already removed.";
  - Nikos can't waive Athens' charge through either address.
- `AStudentsPage_IsNotFound_…`: Giorgos' page under Patras is a 404.
- The skip-link test: Blazor admin pages, plus My schedule as the last MVC page (a bare `#content`, since MVC has no
  `<base>`).
- One test of mine failed for an odd reason. Yannis' fee for this month exists only once a page has opened (billing
  runs when pages open), so the test opens his page first.

**Try it:** open a student from the books and press Change on a charge, then save "12,50,0". You land back on that
charge with the reason. Choose "One-off…" as a discount and watch the two fields appear.

## 16. My schedule: the last MVC page
Two pages in `Components/Pages/`, at the MVC addresses:
- `MySchedule.razor` (`/schedule`, `?tab=availability`, `?tab=book`, `?tab=check-ins`): the week, a teacher's
  availability, checking in to per-class classes, and the teacher's "Who's coming".
- `MyScheduleRoster.razor` (`/schedule/check-ins/{organizationId}/{sessionId}/{date}`): one of the teacher's classes,
  drawn by the same `Roster` component as the admin's page in step 15.

Deleted: `MyScheduleController`, `Views/MySchedule`, `Views/Shared/Roster.cshtml`, `PersonalScheduleViewModel`,
`AvailabilityFormViewModel` and `RosterViewModel`. **There are no controllers left.** The MVC plumbing (layouts,
`MainNav` view component, the tag helper, the global anti-forgery filter) is still registered but serves no page;
step 17 removes it.

### One page, four tabs
The tab is `[SupplyParameterFromQuery(Name = "tab")]`. The page loads only what that tab shows, as the controller
did. A tab that doesn't apply (no per-class classes, or not a teacher) falls back to the week. `WeekGrid` and
`ClassDates`, which this view used to render through the component tag helper, are now ordinary child components.

### Forms that must be there whatever the tab
Check in, Cancel and Remove (availability) are each one form of the page with a button per row (step 10's pattern):
`Book = "12|2026-12-09"`, `CancelBookingId`, `RemoveAvailabilityId`. The three empty forms are drawn at the top,
**outside the tabs**. A post is matched to a form by its name on the page being drawn, so a form that only exists on one
tab would make a post from that tab fail whenever the page was drawn for another. After each one, the page redirects
back to the tab the form was on.

### Add availability: an endpoint again
Each organisation has its own "Add" form with its own day and times, so they post to an endpoint
(`Extensions/MyScheduleEndpoints.cs`, at the old `/schedule/availability`), as Change and Waive did in 15b. A form
name per organisation would break for an organisation the teacher has just left. The endpoint only needs sign-in
(`RequireAuthorization()`): the service saves times only where the person is an approved teacher.

### Personal pages and the first render
The page sets `roles` **last** in `OnInitializedAsync`, and the markup starts with `@if (roles == null) { return; }`.
The first render (before loading finishes, step 15) then draws nothing instead of half a page. An admin-only account is
sent Home, as before.

### Found in the browser
The teacher's class page had no `<h1>` (axe). The MVC page didn't either: it showed only the class's card. It now has
"Who's coming" as its heading.

### Tests
- Checking in posts `_handler=book, Book=…` to `/schedule?tab=book`.
- `MySchedule_RefusesWhatItCantFind_AndAvailabilityNeedsTheToken`:
  - unknown ids for Remove and Cancel, and a garbled Check in, each come back to their tab with the reason;
  - Add availability without the token: 400. With `.RequireAntiforgeryToken()` removed once, this failed; with it
    back, it passed;
  - an unreadable day is refused, and nothing is saved.
- The skip-link test now checks a page with a query string: `/schedule?tab=week#content`.

**Try it:** as Dimitra, open Schedule › Check in to classes and press Cancel (then dismiss it). As Elena, open
Who's coming and a class.

## 17. MVC removed, enhanced navigation back on
Step 16 moved the last page, so this step removes the scaffolding MVC needed and puts back what it gave for free:
- **Deleted:** `Views/` (layouts, `_Head`, `_Messages`, `_Logo`, `_ViewImports`, `_ViewStart`), the `MainNav` view
  component, `ControllerExtensions.Report`, the `@Html.Email` helper, the CSP nonce and `ScriptNonceTagHelper`, and in
  `ServiceCollectionExtensions` the whole `AddControllersWithViews` block: the global anti-forgery filter and
  MVC's wording for values it couldn't read. `Program.cs` lost `MapControllerRoute`. The `[ValidateNever]`
  attributes went too: only MVC's validation read them.
- **Kept:** `UseAntiforgery()` and `AddAntiforgery()`. Blazor forms and the endpoints use the same tokens.

### What MVC gave for free: TempData
Flash messages ("Prices saved.") lived in MVC's TempData, which keeps them in a cookie between the post and the next
page. Without MVC there's no TempData, so `FlashMessageService` now does the same job itself, in a few lines. The
message is turned into JSON and protected with ASP.NET Core's **data protection** (`IDataProtector.Protect`, the same
encryption and signing as the sign-in cookie). It goes into a cookie `.SecretariArt.Flash`, and `Take` reads it and
deletes it. Signed, so nobody can make the site display their own words; encrypted, so a message naming a student
can't be read from the cookie. A tampered cookie shows nothing instead of failing the page (unit tested in
`FlashMessageServiceTests`).

### The CSP without a nonce
No page has had an inline script since 15b. The policy is now `script-src 'self' https://cdn.jsdelivr.net`: only
script *files* run. An injected `<script>` block is refused by the browser even if it got past Razor's encoding.

### Enhanced navigation is back
`<body data-enhance-nav="false">` is gone (QA B3 needed it while some pages were MVC). A link now fetches the next page
and Blazor patches the DOM: no white flash, and scripts and styles stay loaded. Three consequences:
- **`site.js` runs once.** Everything was already delegated on `document`. The two things that run per page
  (scrolling the current admin section or Payments pill into view on a phone) moved into `afterPageLoad()`, called
  on `DOMContentLoaded` and on Blazor's `enhancedload` event.
- **Focus.** A full load starts a screen reader at the top of the new page. A swap left focus on the link that was
  clicked, so nothing announced the new page. On `enhancedload`, site.js now moves focus to `main h1` (with
  `tabindex="-1"`), as single-page apps do, except when the address has a `#fragment`. The next Tab goes into the
  page's content.
- **Forms aren't enhanced.** Posts are still ordinary browser posts (Blazor only enhances a form marked
  `data-enhance`), so post/redirect/get, flash messages and rate limits work as before. The skip link keeps
  `data-enhance-nav="false"`, so it scrolls within the page and is never fetched.

**Seen from test scripts:** the address changes *before* the new content is in. Browser scripts that read the page
right after clicking a link read the old one. `step15.mjs` and `step16.mjs` now wait for the network to settle. The
first runs reported missing content and axe findings that were really half-swapped pages.

### Checks
- 193 tests. `EmailBreaksTests` replaces the `Html.Email` test, and `FlashMessageServiceTests` is new (a round trip,
  shown once, tampered cookie). The integration tests needed no change: they see the same pages and messages.
- `qa-b.mjs` now checks that the B3 click is one *fetch* (an enhanced swap), with no "Enhanced navigation failed".
  It also checks focus on the new `h1`, that Tab goes into the page, the skip link after a swap, and on a phone the
  current section in view after a swap.
- The crawl (134 pages, 0 problems), the signed-out pages, `account.mjs` (flash messages across the password-reset
  redirects) and the step scripts 12–16.
- `CLAUDE.md` describes the Blazor conventions now (admin pages, forms and endpoints, flash messages, scripts).

**Try it:** click around the admin sections: the page changes without the white flash. Use the keyboard after a click:
Tab starts in the new page's content.

### The QA run on everything (1 Dec): what it found
The tester ran rounds 32–36 (every administration page, My schedule, moving around the site). Each finding taught
something about static Blazor:
- **B13, a 500 on "Save settings" (the first render, a third time).** On a post, the posted model (`Input`) is filled
  *before* `LoadAsync` runs, so the page's guard `@if (Input == null)` passed on the first render. That render runs at
  the first `await`, while the *other* form's model (`NewDiscount`) was still null, so its `EditForm` threw. SQLite
  finishes before that first render; LocalDB doesn't. Fix: `OrganizationPage.Loaded`, set after `LoadAsync`, and the
  form pages begin with `@if (!Loaded || Input == null)`. The lesson: guard on "loading has finished", not on one of
  the things being loaded.
- **B12, a refused one-off discount forgot "One-off…".** `InputSelect` writes `value="custom"` on the `<select>`
  (HTML ignores that). The server renderer then marks the matching `<option>` as `selected`, but only options built
  from C#. A wholly literal option, `<option value="custom">One-off…</option>`, is compiled into a plain block of
  markup the renderer can't look inside. So `value="@CustomKind"` (a constant) and `value="@AllScope"`. On an
  ordinary page load `blazor.web.js` happened to fix it up, which is why it showed only after a refused post.
- **B9, Schedule filters wrong after Back.** Not Blazor at all. On Back the browser restores form fields as they were
  when the page was left, including a choice that was never submitted. `autocomplete="off"` on the GET filter forms
  (Schedule, Books, Enrolments) makes the boxes show the address's filter.
- **B10 and B11, messages out of sight.** After Record payment, Change or Waive, the page comes back at the charge
  (`#charge-12`), but the flash message is at the top. A refused one-off charge came back at the top, with its reason
  1,700 px down. Now the two forms post to their own section (`action="…#add-charge"`). The browser keeps that
  `#fragment` through the redirect after a successful save. `site.js` moves the flash messages (`.flash`) into the
  element the address points at.
- **B8.** The Rules summary's server wording ("No days", "14 Sep") and script wording ("on no days yet", "14 Sept")
  differed. Both now say "on no days yet", "Mon–Sat" and "14 Sep 2026".
- **B6 and B7** are questions for the product (removing members; enrolment checking other organisations' timetables).

## 18. Interactive Server: a live clash check on the class form
Until now every page was **static**: the server renders HTML, the browser shows it, and nothing runs on the server
until the next request. This step adds the first **interactive** part: as the admin picks a group, day, time and room in
"Add a class" (or "Move it"), the timetable's verdict appears beside the fields. "It fits", "Can go here, with a
note", or "Can't go here" with the reasons: the same `ScheduleChecker` problems and warnings that saving uses.

### Turning it on
- `services.AddRazorComponents().AddInteractiveServerComponents()` and
  `app.MapRazorComponents<App>().AddInteractiveServerRenderMode()` (the SignalR endpoint `/_blazor`).
- `_Imports.razor`: `@using static Microsoft.AspNetCore.Components.Web.RenderMode`, so a page can write
  `@rendermode="InteractiveServer"`.
- Nothing else in the page: `blazor.web.js` (already there) opens the connection when an interactive component is on
  the page. The CSP needed no change: `connect-src 'self'` covers a WebSocket to the same site.

### An island in a static form
`Components/Shared/SessionFields.razor` holds the four fields and the verdict. `SessionForm` (still a static
`EditForm`) renders it with `@rendermode="InteractiveServer"`. Only the island is interactive; the page, the
layout and the form around it stay static. The island's inputs are ordinary `<input>`/`<select>` named
`Input.GroupId` and so on, so the form's button still makes an ordinary post with them, the page saves, and it checks
again (the timetable may have changed). The island only *advises*.

**What happens, in order:**
1. **Prerendering.** The page is rendered on the server as usual, and the island renders inside it with the values it
   was given. The first paint already shows a verdict (after a refused post, "Can't go here" with the reason). The page
   also carries a marker (`<!--Blazor:{"type":"server",...}-->`) with the island's parameters, serialised and protected.
2. **Connecting.** `blazor.web.js` opens a WebSocket to `/_blazor` (a SignalR **circuit**), and the server creates the
   island again, now interactive, from those parameters. It re-renders; `RendererInfo.IsInteractive` is now true (the
   verdict box gets `data-live="on"` once its start-up has finished, which the browser script waits for).
3. **Each change.** The browser sends the `change` event over the circuit. The island runs `CheckAsync` on the server,
   and Blazor sends back only the DOM changes.

**Parameters must be plain values.** They travel through the page, so the island takes ids, a day and a time, not the
lists of groups and rooms. It loads those itself, on the server.

### Why on the server, not WebAssembly
The check needs the whole organisation's timetable: every class, room, teacher's availability and students' other
classes, in other organisations too. Sent to the browser, that would leak other schools' data and be large. On the
server only the verdict goes out. (Steps 19–21 use WebAssembly where the opposite holds: the work needs only what's
already on the page.)

### Things that are different once a component is interactive
- **Authorisation inside the component.** The page's policy ran once, for the page request. The island keeps running
  afterwards on its own connection, so it checks again that the person is an active admin of this organisation
  (`IsActiveAdminAsync`) before loading anything, and again on every change (step 22b): a circuit can stay open for
  hours, and the person may stop being an admin, or the school stop being active. Once refused, the open form stays
  refused until it's reloaded, so a late answer can't switch it back on.
- **The database context.** In static rendering, a request's services live for one request. In a circuit they live as
  long as the connection, and change events can overlap. Each check therefore takes a fresh scope
  (`IServiceScopeFactory.CreateAsyncScope()`), so its own `DbContext`, and a counter drops answers that arrive after a
  newer one.
- **`@bind` and `@bind:after`.** `@bind="groupId"` keeps the input and the component's field in step on each
  `change`; `@bind:after="CheckAsync"` runs the check afterwards.
- **The time field.** `@bind` on `<input type="time">` is special in Razor: it binds a `DateTime`. With a `TimeOnly?`
  and `@bind:format` it never accepted the browser's "18:00", and the field emptied itself after every change. The
  island writes the two halves of `@bind` by hand: `value="@startsText"` and
  `@onchange="TimeChangedAsync"`, and parses the text.
- **Prerendering's catch.** Between the first paint and the connection (a fraction of a second), the fields can already
  be changed, but nothing is listening. The interactive render then puts back the island's own values, so a time typed
  in that moment is lost. A person rarely beats it; a script does (the first runs of `step18.mjs` did), so the script
  waits for `data-live="on"`.

### Generate's "Working it out…"
The plan also listed a waiting state on Generate. It has been there since step 14 (`site.js` disables the button and
changes its text on submit), so it stays a script: no server round trip is needed to say "wait".

### Tests
- The clash test now also checks the island's marker (`"type":"server"`) and its first-paint verdict after a refused
  add ("Can't go here … Studio A is taken by …").
- `step18.mjs`, in the browser against LocalDB:
  - the WebSocket opens under the CSP;
  - a clash shows at once, and the verdict follows the choice without any post;
  - `aria-live` and axe are fine;
  - a refused add still posts and comes back with the message under the room;
  - "Move it" is checked on arrival and again at 03:00.
- The island's own authorisation check isn't covered by a test yet: it needs a component test (bUnit, step 22b).

**Try it:** open Schedule › Add a class and pick a group, a day, a time and a room; then change the room. Open your
browser's developer tools › Network › WS and watch the small messages go back and forth.

## 19. WebAssembly: the client project, and the Rules summary in the browser
Step 18's island ran on the server. This one runs **in the browser**: .NET itself, compiled to WebAssembly, downloaded
once and run by the page. On the Rules page, "In short" and the day bar now follow the form as you type, worked out
by C# in the browser. No request, no connection. The JavaScript that did it (`updateRulesSummary` in `site.js`) is
gone.

### A second project: `src/SecretariArt.Client`
Code for the browser has to be compiled for it, so it lives in its own project (`Sdk="Microsoft.NET.Sdk.BlazorWebAssembly"`,
package `Microsoft.AspNetCore.Components.WebAssembly`):
- `Program.cs`: the browser side's start-up (`WebAssemblyHostBuilder`). No services: these components need nothing
  but what the page gives them.
- `Rules/RulesState.cs`: the form's values as plain data.
- `Rules/RulesSummary.cs`: the summary's wording, as pure C#.
- `Rules/RulesFields.razor`: the fields and "In short". `Rules/FieldError.razor`: one field's message (step 22
  moved it to `Forms/FieldError.razor`, for every form).

**Which code runs where:**
- The server project **references** the client project. Two things follow. The server can render the client's
  components too (for the first paint), and when the site is built, the client's assemblies and the .NET runtime are
  published into `wwwroot/_framework` and served as files.
- The client project can't see the server's code: no `DbContext`, services, entities or view models. Anything the
  browser needs must be in the client project or be handed to it. So `RulesState` holds day names, times as text and
  numbers, not `RulesViewModel` with its `TeachingDays` enum.

**Turning it on** (`Program.cs`, `ServiceCollectionExtensions`): `.AddInteractiveWebAssemblyComponents()`, and
`.AddInteractiveWebAssemblyRenderMode().AddAdditionalAssemblies(typeof(RulesSummary).Assembly)`. The last part tells
the server where the client's components are, so it can render them. The page then writes
`<RulesFields @rendermode="InteractiveWebAssembly" State="…" />`.

**The Content Security Policy** gets `'wasm-unsafe-eval'` in `script-src`. Browsers treat compiling WebAssembly like
`eval`, so it needs permission. This one covers WebAssembly only: JavaScript `eval()` and inline scripts are still
refused.

### Rendered twice, from one piece of state
1. **On the server, with the page.** `RulesFields` renders inside the static form, from `State`. The first paint has
   every field and the summary. Without this, the page would sit empty until the runtime arrived.
2. **In the browser.** The page carries a marker with the component's name and its parameters, serialised to JSON
   (`<!--Blazor:{"type":"webassembly","assembly":"SecretariArt.Client",…}-->`). `blazor.web.js` downloads the
   runtime and the client assembly, creates the component from that JSON, and takes over the HTML. From then on, each
   keystroke runs `RulesSummary.Lines` in the browser.

**Parameters are serialised**, so they must be plain data: `RulesState`, `int[]`, `Dictionary<string, string>`,
strings. A `RenderFragment`, a service, or an entity with navigation properties can't make the trip.

**One piece of code for both renders.** `RulesSummary` is used by the server's first paint and by the browser
afterwards, so they can't drift apart. That's exactly what had gone wrong between Razor and JavaScript (QA, B8).
Because it's plain C#, it's unit-tested like a service (`tests/.../Client/RulesSummaryTests.cs`).

### Why no API is needed
The summary depends only on the fields, and the fields are all in the island. Nothing has to come from the server
after the first paint, so there's no endpoint to write, secure or rate-limit. (Step 18 was the opposite: the clash
check needs the whole timetable, which must not go to the browser, so it ran on the server.) The rule of thumb:
**WebAssembly for work on what's already on the page; Interactive Server for work that needs server data.**

### The island owns the fields again
As in step 18, the static form keeps saving: the island's inputs are named `Input.Days`, `Input.DayStarts`, … and post
with it, and the page validates and saves as before. After a refused save, the page collects each field's message
from the `EditContext` (`FieldMessages.Of(form)` in `Components/Shared/FieldMessages.cs`; until step 21 a `Messages`
method in `Rules.razor`) and passes them in as a dictionary. The island shows them with `FieldError`,
next to their fields. Times and dates are kept as the browser writes them (`value=` and `@oninput`), and
`RulesSummary.Time` reads "20:30:00" as "20:30": Edge gave the time with seconds, and the summary printed them.

### What it costs
The first visit to Rules downloads the .NET runtime and a few assemblies: a few MB compressed (the published
`_framework` folder is 16 MB with every file in three forms: plain, Brotli and gzip). The browser caches it; files are
fingerprinted, so a new version is fetched only when it changes. In Development, the summary went live about
4 seconds after the page opened (with debugging files). Until then the server's summary is shown and the fields work;
only the live update waits.

**Leaving the page early.** Typing another address before the runtime has loaded aborts its downloads, and the
browser logs each one as an error. Following a link doesn't: enhanced navigation keeps the page, and the downloads
finish in the background. The crawler (which types addresses) now ignores aborted `_framework` downloads, and only
those.

### Packages, and a vulnerability
`Microsoft.AspNetCore.Components.WebAssembly.Server` 10.0.13, the version the other ASP.NET packages use, has a
known high-severity vulnerability (NuGet warning NU1903, GHSA-g27p-qf6j-c96c). Both WebAssembly packages are on
10.0.15, and `dotnet list package --vulnerable` is clean. CLAUDE.md notes the exception.

### Building and deploying
- `SecretariArt.slnx` lists the client project. CI builds the solution, so nothing else changed there.
- The `Dockerfile` copies both project files before `dotnet restore`, then both folders. I couldn't build the image
  here (Docker's engine wasn't running). `dotnet publish`, which is what the image runs, puts the client files in
  `wwwroot/_framework`. CI builds the image on push.

### Tests
- `RulesSummaryTests`: days as a range or a list, every line's wording, times without seconds, the day bar.
- The Rules integration test checks the island's marker (`"type":"webassembly"`, `SecretariArt.Client`) in the page.
- `step19.mjs`, in the browser:
  - the server's summary on the first paint, and the same text once WebAssembly starts;
  - the runtime and client assembly downloaded under the CSP;
  - every line following the fields, with no request to the server while typing;
  - a refused save with the message under the days and the typed values kept;
  - axe and phone width.

**Try it:** open Rules with the developer tools' Network tab open, and watch `_framework/dotnet.native…wasm` arrive.
Then change "Day ends" and see that no request is made. Open the page source and find the `webassembly` marker with
your rules in it.

## 20. WebAssembly: the people filter, copying a link, and code shared with the server
Three small WebAssembly islands replace the last behaviour scripts in `site.js` that worked on page data:
- **`Members/PeopleTable.razor`**: the People table on Members, with the role buttons and the search box. The rows are
  data (`PersonRow`), and the table shows the ones that match.
- **`Members/CopyLinkButton.razor`**: "Copy invite link", through JavaScript interop.
- **`Courses/StudentPicker.razor`**: "Add students" on a course's page, the tick boxes and their name filter. It sits
  inside the group's plain form, which posts the ticked `StudentIds` to its endpoint as before.

### Sharing code: `TextMatch` and `EmailBreaks` move to the client project
The search ignores case and accents ("dimitra", "DÍMITRA" and "Dimitra" are the same; Greek capitals have no accents).
The server has always done that with `TextMatch` (Enrolments' search, the books' search, duplicate names). The
browser did it with a JavaScript copy of the rule in `site.js` (`peopleKey`). Two copies of one rule can drift apart,
as the Rules summary had (QA, B8).

Now `TextMatch` (and `EmailBreaks`, which `<EmailText>` and the people table both use) live in
`SecretariArt.Client/Text`. Code in the client project is visible to both sides:
- the **browser** runs it inside the islands;
- the **server** references the client project, so its services and pages use the very same class.
  `<Using Include="SecretariArt.Client.Text" />` in `SecretariArt.csproj` makes the namespace global there, so the
  services didn't change.

The rule for what can move there: **plain .NET only**, with no `DbContext`, `HttpContext` or server-only package.
`TextMatch` needs nothing but `System.Globalization`. **Does `string.Normalize` work in the browser?** Accent folding
relies on Unicode normalisation, and the WebAssembly runtime trims what it ships. Tested in the browser:
"Dímitra" and "DÏMÎTRÀ" find Dimitra (`accents.mjs`).

### JavaScript interop: `IJSRuntime`
C# in the browser can't call browser APIs (the clipboard, `prompt`) itself. `IJSRuntime` calls a JavaScript function
by name and waits for its result:
```csharp
await JS.InvokeVoidAsync("navigator.clipboard.writeText", Link);         // a function path from window
await JS.InvokeAsync<string?>("prompt", "Copy this invite link:", Link);  // when there's no clipboard
```
No JavaScript of ours was needed: both are the browser's own functions, and a failed call (permission refused) comes
back as a `JSException`. The button stays disabled until the island is running (`RendererInfo.IsInteractive`),
because during prerendering there's no JavaScript runtime to call.

### Lists as data, filtered in C#
`PeopleTable` gets `List<PersonRow>` (name, initials, email, phone, roles, "is me", the name's `lang`). The page builds
the list on the server; it is serialised into the island's marker. The island works out each person's search key once
(`OnParametersSet`). `Shown` is just a LINQ query over the rows, re-run on every render. `@bind:event="oninput"` on the
search box re-renders on each keystroke. Before, `site.js` hid and showed `<tr>` elements by `data-` attributes the
server had written.

The rows' role badges and wrapped emails are written by the island now, since it can't use the server's
`<RoleBadge>` and `<EmailText>` components (they're in the server project). The markup is the same.

### Parameters are base64 in the page
A WebAssembly island's parameters are JSON, **base64-encoded** inside its marker (`"parameterValues":"…"`). The test
that checked the invite link in a `data-link` attribute now decodes the markers.

### Tests and checks
- The integration tests still see every person, the invite code and the link (decoded from the marker).
- `step20.mjs` in the browser:
  - Teachers shows only teachers, and the button is pressed;
  - the search ignores case and finds emails, "No one matches" shows when nothing does, and filtering makes no request;
  - the clipboard holds the invite link (Playwright granted clipboard access), and the label says "Link copied" and
    comes back;
  - Add students: the filter narrows the names, and a ticked name stays ticked while hidden;
  - axe on both pages.
- `accents.mjs`: accent folding runs in the browser.
- Older scripts updated: step 9 and step 11 wait for the islands, and step 11 also waits for enhanced navigation's
  swap after a link. Its unfinished runs had left 4 "Browser course" courses, deleted through the app.
- Crawl: 134 pages, 0 problems.

**Try it:** on Members, search for a name without its accents, or in capitals. Press "Copy invite link" and paste
somewhere.

## 21. WebAssembly: the payment forms' toggles, and two-way binding
The last three form toggles in `site.js` become WebAssembly islands, in `SecretariArt.Client/Payments`:
- **`CoursePrices.razor`**: the whole Courses table on Prices. Choosing how a course is paid changes "a month" /
  "a class", and "No price yet" switches the price box off.
- **`NoShowFields.razor`**: the no-show box and the cancellation hours on Settings. The hours show only while the box
  is ticked.
- **`DiscountFields.razor`**: the discount form's fields on a student's page. The % and Reason fields are shown, and
  required, only for "One-off…".

What they replaced: three `change` listeners in `site.js`, which found elements by id or class and set `hidden`,
`disabled` and `required` by hand. Each page still owns its `EditForm`, checks and saves as before; the islands'
plain inputs carry the model's names (`Input.CancelHours`, `GiveDiscount.Kind`…), so they post with it. After step 21,
`site.js` still holds the confirm prompt, scrolling the admin pills, moving flash messages, focusing the heading and
Generate's "Working it out…". This step removes the last form toggles, not the last scripts.

### `@bind`: the field and the variable stay in step
In `NoShowFields.razor`:
```razor
<input type="checkbox" name="Input.BillNoShows" value="true" @bind="billNoShows" />
<div class="mb-3 cancel-hours" hidden="@(!billNoShows && !Errors.ContainsKey("CancelHours"))">
```
`@bind` is two-way: Blazor writes `billNoShows` into the box, and when the box changes (the `change` event) it writes
the box back into `billNoShows` and renders again. The `hidden` test reads the same variable, so the hours follow.
Nothing to look up, no ids. The same in `CoursePrices.razor`: `@bind="row.Pricing"` on the select, and the unit and
the box are just expressions, `@PriceUnit.For(row.Pricing)` and `disabled="@PriceUnit.IsOff(row.Pricing)"`.

**`@bind:after`, which we don't need.** It runs a method once the bound value has been set:
```razor
<input @bind="percent" @bind:after="Recalculate" />
@code {
    private void Recalculate() => newTotal = total * (1 - Parse(percent) / 100);
}
```
Use it when something must *happen* after a change: work out and store a value, move the focus (`ElementReference.FocusAsync()`),
call JavaScript, or load something. Ours never need it: everything that changes is written in the markup from the bound
value, and re-rendering is enough.

### First paint on the server, then the browser
As in step 19, each island renders twice. The server's render is the first paint, and it's already right: the hours
are hidden, the box disabled, % and Reason shown and required after a refused one-off. Until WebAssembly has loaded,
the fields work as before; only the toggling waits. With JavaScript off, the forms still post and save.

### What the browser can't see
The client project can't use the server's `CoursePricing` enum or its `Display()` labels. So the page passes options
as plain data, `Choice(Value, Label)` (`Payments/Choice.cs`), built on the server:
```csharp
new[] { CoursePricing.NotSet, CoursePricing.Monthly, CoursePricing.PerClass }
    .Select(p => new Choice(p.ToString(), p.Display())).ToList();
```
`PriceUnit.cs` holds the two names it needs as text ("NotSet", "PerClass"). `PriceUnitTests` checks they match the
enum, so a rename can't break the island quietly. Each course row is a `CoursePriceField`.

Every `<option>` is built from a C# value (`value="@option.Value"`, `value="@CustomKind"`). The server marks the
chosen option `selected` only for options it can see into; a literal `<option value="custom">` is plain markup to it,
and came back unchosen after a refused form (QA, B12).

### One island for the whole table
An island is marked in the page by HTML comments around it. One island per row would put those markers between `<tr>`
elements, where the browser and Blazor don't agree on what's there. So `CoursePrices` is the whole table.

### What `InputNumber` and `InputBase` did for free
- **What was typed comes back.** A typed "1.5" hours doesn't bind to an `int?`: the page gets nothing. `InputNumber`
  remembered the attempted text; a plain input doesn't. So the island takes the hours **as text**, and
  `PaymentsSettings.razor` (`HoursText`) hands it the posted text after a post, or the saved number otherwise.
- **`aria-invalid`.** `InputBase` marked a field with a message for screen readers. The plain inputs do it by hand:
  `aria-invalid="@(Errors.ContainsKey("CancelHours") ? "true" : null)"` (null leaves the attribute out). Step 22
  shortened it to `Errors.Invalid("CancelHours")`.
- **The checkbox.** `value="true"`: ticked posts `true`, unticked posts nothing, which binds as `false`.

The messages arrive as in step 19, a dictionary from the `EditContext`. That helper is now shared:
`FieldMessages.Of(form)` in `Components/Shared/FieldMessages.cs`, used by Rules, Settings and a student's page. One
decision: the hours show, with their message, even when the box is unticked, so a refusal never hides its reason.

### `@key="RenderKey"`: a fresh island on each visit
A bug the review found. Untick the no-show box without saving, then follow the "Settings & discounts" tab again. Enhanced navigation
compares the new page with the old one, finds the same WebAssembly component, and keeps it. If its parameters haven't
changed, it isn't even told: the box stays unticked, though the saved value is ticked. Copying the parameters in
`OnParametersSet` didn't help, because it isn't called.

The fix is `@key`, which tells Blazor "this is a different one if the key differs".
`OrganizationPage.RenderKey` is a new GUID on every request, and each island gets `@key="RenderKey"`. On each visit
the key changes, so the browser throws the old island away and starts again from what the server just rendered.

### Tests and checks
- `PaymentFlowTests`, one per island: the first paint (unit, disabled box, hidden hours, hidden one-off fields), the
  island's parameters decoded from its marker, a refused post keeping every value as typed ("1.5" hours included), the
  message with `aria-invalid`, and a save that still works.
- `PriceUnitTests`: the unit, the box, and the names matching the enum.
- `step21.mjs` in the browser: each toggle, a refused save, and an unsaved change then the same tab again.
  `step21-nojs.mjs`: with JavaScript off, the first paint is right and the forms save.

**Try it:** on Settings, untick "Bill students who check in but don't come" and watch the hours go; then click the
"Settings & discounts" tab again and see the box ticked once more. On Prices, choose "Per class attended" and watch
"a month" turn into "a class".

## 22. Field errors a screen reader can follow
QA found it (B14): on Payment settings, save "Fees are due on day" 31 and the field is marked invalid, but a screen
reader never says why. The message "Choose a day from 1 to 28…" sat under the field, unconnected to it. A sighted
person sees the two together; a screen-reader user hears only "invalid", or nothing, because focus was on the page.
This step links every message to its field, on all 16 forms and the islands, and moves focus to the first field with
a problem.

### Two attributes a screen reader reads
- **`aria-invalid="true"`**: "this field has a problem". The screen reader says "invalid" with the field's name.
- **`aria-describedby="id1 id2"`**: "read these elements too". When the person reaches the field, the screen reader
  reads its label, then the text of each element named, in that order.

So the due day now names its message first, then its hint (`Components/Pages/Admin/PaymentsSettings.razor`):
```razor
<InputNumber id="due-day" … aria-describedby="due-day-error due-day-help" />
<FieldMessage For="() => Input.DueDay" Id="due-day-error" />
<div class="form-text" id="due-day-help">Monthly fees are due on this day…</div>
```
Reaching the field after the refused save, a screen reader says something like: "Fees are due on day, 31, invalid.
Choose a day from 1 to 28, so it exists in every month. Monthly fees are due on this day…". **Error, then hint**: the
reason comes first because it's what the person needs now. Every field follows the pattern: its message's id is
`{the field's id}-error`.

### Why the message is always there, even empty
`aria-describedby` names an id. If the message element only existed after a refused save, a field naming it would
point at nothing the rest of the time: a broken link, which accessibility checkers flag. And writing the attribute
only when there's a message would mean an `if` on every one of the 60-odd fields. So `FieldError`
(`SecretariArt.Client/Forms/FieldError.razor`, moved from `Rules/`) always writes the element, and just leaves it empty
and unstyled when there's nothing to say:
```razor
<div id="@Id" class="@(Message != null ? "invalid-feedback d-block" : null)">@Message</div>
```
An empty element adds nothing to what the screen reader reads, so the field can name it all the time.

### `FieldMessage`: our replacement for `ValidationMessage`
Blazor's `<ValidationMessage For="…">` can't be given an id, and it writes **one `<div>` per message**. Register's
password can break several rules at once ("needs a digit", "needs an upper-case letter"), so there would be several
divs and no single id to name. `Components/Shared/FieldMessage.razor` does what `ValidationMessage` did, then differs:
- it takes the form's `EditContext` as a **cascading parameter** (the `EditForm` passes it to everything inside);
- it listens to `OnValidationStateChanged`, so messages added later (a refused save, Identity's errors) show too;
- it joins all the field's messages into one string and hands them to `FieldError`, with the `Id` you give it.

All 45 `ValidationMessage`s are replaced. `FieldMessages.Joined(form, field)` does the same joining for the islands,
which used to show only the first message (`FieldMessages.Of(form)` now uses it).

### Who sets `aria-invalid`: `InputBase` and plain inputs
- **Blazor's input components** (`InputText`, `InputNumber`, `InputDate`, `InputSelect`…) all derive from
  `InputBase`, which adds `aria-invalid="true"` by itself when the field has a message. On these, we only add
  `aria-describedby`.
- **Plain `<input>`s in the islands** have no `InputBase`, so they say it themselves. The island gets the messages as a
  dictionary, and `SecretariArt.Client/Forms/FieldErrors.cs` reads it:
  `aria-invalid="@Errors.Invalid("DayStarts")"` and `<FieldError Message="@Errors.Message("DayStarts")" … />`.
- **Groups of boxes** (Rules' teaching days, a bundle's courses, Join's Student/Teacher radios) have no single field to
  carry the message. Each box names the group's message and says it's invalid. `InputRadio` doesn't set `aria-invalid`
  either, so `JoinForm.razor` uses `editContext.Invalid(() => Input!.Role)`, a small helper in `FieldMessages.cs`.

### A typed amount that can't be read is the field's problem
Amounts and percentages are posted as text and read with `MoneyText` (step 15). When "1.250" couldn't be read, the
page used to show an alert above the form, not linked to anything. Now it adds the message to the field, through a
`ValidationMessageStore` (step 4's tool), so it shows and links like any other:
```csharp
form.AddMessage(nameof(ChargeFormViewModel.Amount), unclear ?? "Enter the amount as a number, e.g. 12.50.");
```
The handler now takes the form's `EditContext` as a parameter: `OnValidSubmit="AddChargeAsync"` passes it when the
method accepts one.
`AddMessage` is in `FieldMessages.cs`; used on Payment settings and a student's page.

### Focus on the first field with a problem
Your decision: after a refused save, the cursor goes to the first invalid field, so the screen reader reads the field,
"invalid" and the reason straight away, and the person can type the fix. `focusFirstInvalidField()` in
`wwwroot/js/site.js` runs after a full load and after each enhanced navigation (`enhancedload`):
- it picks the first visible `[aria-invalid="true"]`, preferring one inside the part of the page the address points to
  (`#add-charge`, after a refused one-off charge: step 17's B10/B11);
- if it finds one, it wins over step 17's "focus the page's heading".

**The island problem.** An island's first render comes from the server. When WebAssembly (or Interactive Server)
starts a few seconds later, Blazor **replaces that HTML with its own**. The field that had focus is removed from the
page, and focus falls back to `<body>`. The browser's jump to `#part` can take focus too. So `keepFocus` watches
for a few seconds and puts focus back on the field (or its replacement, found by id, or by name and value for a
checkbox). It stops as soon as the person moves on (they click or focus something else), when the address changes,
or after 30 seconds.

The security check found one more thing: `decodeURIComponent` throws on a broken address like `…/settings#%`, which
stopped `site.js` altogether. `hashTarget()` catches that and treats it as no target.

### `@key` on every island
Step 21's fix (`@key="RenderKey"`, a fresh island on each visit) is now on every island: Members' `PeopleTable` and
`CopyLinkButton`, and `StudentPicker`. A course page has one picker per group, and keys must differ between siblings,
so its key is `$"{RenderKey}-{group.Id}"`. The class form's Interactive Server island (`SessionFields`) had the same
bug, an unsaved choice kept after following the same tab; `SessionForm.razor` gives it its own per-request key.

### What MVC did
`<span asp-validation-for="DueDay" class="invalid-feedback d-block">`: the span was always there, but had no id, and
nothing linked it to the input. MVC had the same gap; QA just hadn't looked for it before.

### Tests
- `tests/.../Integration/FieldErrorAssertions.cs`, `AssertErrorsLinked(html, …)`: every field with
  `aria-invalid="true"` names ids that exist on the page once, the first holds a message, and every message shown is
  named by some field. One overload also checks a given field holds a given message.
- Used after refused posts on Register (a weak password: every rule, one message), Join without a role, Classrooms,
  Rules (no days), the class form (no room), Settings (day 31, the hours, an unreadable percentage) and a student's
  page (an unreadable amount or percentage, now under its field; no discount chosen). We broke a link on purpose to
  see the check fail before trusting it. 216 tests.

**Try it:** on Payment settings, set the due day to 31 and save. The cursor lands in the field. With Narrator on
(Ctrl+Win+Enter), Tab away and back to hear the reason. In the developer tools, look at the field's `aria-describedby`
and find both ids on the page.

## 22b. Component tests
Until now our islands were tested two ways: integration tests saw their **first paint** (the server's HTML, the
parameters decoded from the marker), and browser scripts clicked them. Nothing in `dotnet test` ever clicked a role
button or typed in a search box. This step adds **bUnit** (package `bunit` 2.15.2) and a test class per component in
`tests/SecretariArt.Tests/Components/`.

### What bUnit renders
No browser and no server. bUnit runs a component in a **test renderer**: the same Blazor engine that runs it in the
page, writing into an in-memory copy of the HTML instead of a real page. The test can then find elements with CSS
selectors and fire events on them, and the component re-renders as it would live (`PeopleTableTests.cs`):
```csharp
IRenderedComponent<PeopleTable> cut = Render<PeopleTable>(p => p.Add(c => c.People, People));
cut.Find("input[type=search]").Input("ελενη");
Assert.Equal(["Ελένη Δημητρίου"], Names(cut));
```
`Render<T>` passes parameters as the page would; `.Input()`, `.Change()` and `.Click()` fire the events `@bind` and
`@onclick` listen to. (`cut` is bUnit's usual name: "component under test".) Each test class inherits `BunitContext`,
which also holds a **services** container, so a component's `@inject` can be given real or fake services.

What the tests cover: the Rules summary and day bar, and the ids its fields name; the People table's pressed button
(`aria-pressed`) and its search ignoring case and accents; Add students' filter; the payment toggles (no-show hours,
the one-off discount fields, a course's price unit); the copy button; and who the class form's live check answers.

### `RendererInfo`: say where it runs
Our islands read `RendererInfo.IsInteractive` (the copy button stays disabled until it runs; `data-live` says the check
is live). bUnit 2 refuses to render a component that reads it until the test says where it runs. So
`Components/WebAssemblyIslandTest.cs` is a base class that says "in the browser, live":
```csharp
protected WebAssemblyIslandTest() => SetRendererInfo(new RendererInfo("WebAssembly", isInteractive: true));
```
`CopyLinkButtonTests` sets it itself, to test both moments: `isInteractive: false` is the server's first paint, and
the button must be off.

### Mocking JavaScript
In a test there's no browser, so no clipboard. bUnit puts a stand-in for `IJSRuntime` in its place, and it's
**strict**: a JavaScript call the test hasn't planned fails the test. So the test writes down exactly what the button
may ask of the browser (`CopyLinkButtonTests.cs`):
```csharp
JSInterop.SetupVoid("navigator.clipboard.writeText", Link).SetVoidResult();
cut.Find("button").Click();
JSInterop.VerifyInvoke("navigator.clipboard.writeText");
```
A second test makes the clipboard throw a `JSException` (permission refused) and checks that the button falls back to
`prompt`. A third waits (`WaitForAssertion`) for "Link copied" to turn back into "Copy invite link" after 2 seconds.

### Faking the sign-in
`SessionFields` (the class form's live check, Interactive Server) asks "is this person an active admin of this
organisation?" before it loads the timetable. To test that answer, `SessionFieldsTests.cs` registers the **real**
services over in-memory SQLite in bUnit's container, and uses bUnit's stand-in for who is signed in:
```csharp
_auth = AddAuthorization();                                  // supplies the AuthenticationState the component awaits
_auth.SetAuthorized(user.UserName!);
_auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, user.Id));
SetRendererInfo(new RendererInfo("Server", isInteractive: true));
```
An active admin gets a verdict ("ends 11:30"). Six outsiders get none, and the room, course and group names from the
database never appear in the markup: another school's admin, a pending admin, a student here, a teacher here, an admin
of a school that isn't active, and someone signed out (`SetNotAuthorized()`). An admin who loses their rights while
the form is open (made pending, or the school no longer active) gets no verdict on the next change: the component now checks
again on every change, and stays refused once refused.

**Wait for something positive before testing for absence.** At first the outsider tests checked "no verdict" straight
after `Render`. They passed, but only because SQLite answers at once: a deliberately slowed-down check still passed
them, before the verdict had had time to appear. So `data-live="on"` now appears only once start-up (the rights check,
the lists, the first verdict) has finished, and the tests wait for it first:
```csharp
cut.WaitForAssertion(() => Assert.Equal("on", cut.Find(".live-check").GetAttribute("data-live")));
```
Only then does "nothing here" mean nothing will come.

**A real bug it found.** `SessionFields` read the user with `User.UserId()`, which **throws** when no one is signed
in. So for a signed-out person it crashed instead of answering "not allowed". It now reads the claim directly and
treats "no one" as an answer (`Components/Shared/SessionFields.razor`):
```csharp
string? userId = (await AuthenticationState).User.FindFirstValue(ClaimTypes.NameIdentifier);
```
In the running app `/_blazor` already requires sign-in, so no one could reach it; the component is now safe on its own.

### What bUnit can't do: keep a tick
A ticked checkbox is the **browser's own state**: the person ticks it, and nothing in our code writes `checked`. bUnit
rebuilds its copy of the HTML from the component on every render, so a tick made in a test doesn't survive the next
render. `StudentPickerTests` checks what it can: filtering only hides names (every `StudentIds` box stays in the form),
and clearing the filter shows everyone again (`ClearingTheFilter_ShowsEveryoneAgain`). The whole story, "tick Maria, filter her out, add, and she's enrolled", stays
in the browser script (`step20.mjs`), where a real browser keeps the tick.

### Proving a test can fail
A test that can't fail proves nothing. Each component's tests were run once against a deliberately broken copy of the
component and seen to fail, then the break was undone (as step 22 did for the field-error check).

### Four kinds of test, and what each is for
| Kind | What it runs | Good for | Example |
|---|---|---|---|
| **Unit** (`Services/`) | One class, with in-memory SQLite where it needs data | Business rules, quickly and in detail | `TimetableGeneratorTests`: filling the gaps keeps the classes there |
| **bUnit component** (`Components/`) | One component in a test renderer | What a component shows and does when clicked or typed in | `PeopleTableTests`: "ελενη" finds "Ελένη" |
| **Integration** (`Integration/`) | The whole app in memory (`WebApplicationFactory`), real HTTP posts | Routing, sign-in, policies, forms and redirects together | `PaymentFlowTests`: an admin records a payment and the student is told |
| **Browser** (`*.mjs` scripts, the QA tester) | The real app in Edge (Playwright) | JavaScript, WebAssembly starting, focus, the browser's own state, accessibility (axe) | `step20.mjs`: a ticked name stays ticked while hidden |

Work down the table: test a rule as a unit if you can, and use the slower kinds for what only they can see.

### What MVC had
Nothing like it. A view couldn't run on its own, so MVC views were only tested through integration tests (their HTML)
and the browser. Components are classes with parameters, which is what lets bUnit render one alone.

**Try it:** `dotnet test --filter "FullyQualifiedName~Components"`. Then break something, say remove `@bind:event="oninput"`
from `PeopleTable.razor`'s search box, and run it again.

## 22c. Looking back: what milestone 7 changed, and where to go next
This step changed only documents: the README now explains how the front end is built, `CLAUDE.md` holds the island
conventions, `docs/NOTES.md` describes today's security headers and tests, and `qa/TESTER.md` has a final round for
the islands. This section steps back from the single steps and looks at the whole milestone.

### What changed, in one table
Every page is now a Razor component that the server renders as plain HTML. Eight small parts react while you choose, type or click:
seven WebAssembly islands in `src/SecretariArt.Client` (the Rules fields, `PeopleTable`, `CopyLinkButton`,
`StudentPicker`, `CoursePrices`, `NoShowFields`, `DiscountFields`) and one Interactive Server island
(`Components/Shared/SessionFields.razor`).

| In MVC | In Blazor now | Step |
|---|---|---|
| A controller action and its view | A page component with `@page "/address"`; loading in `OnInitializedAsync`, saving in the form's handler | 1, 5 |
| `OrganizationAdminController`, the admin base class | `OrganizationPage` (`Components/Pages/Admin/OrganizationPage.cs`), plus the policy in the folder's `_Imports.razor` | 9 |
| `_Layout.cshtml`, `_ViewStart` | `MainLayout.razor`, `AdminLayout.razor`, `@layout` | 2, 9 |
| Partials and view components | Child components with parameters (`Components/Shared/`, `Layout/MainNav.razor`) | 2, 6 |
| `asp-for`, model binding, `ModelState` | `EditForm`, `[SupplyParameterFromForm]`, `EditContext` and `ValidationMessageStore` | 3, 4 |
| `asp-validation-for` | `FieldMessage` and `FieldError`, linked to the field with `aria-describedby` | 22 |
| TempData for "Saved." messages | `FlashMessageService`, a protected cookie | 4, 17 |
| Actions several views posted to | Minimal-API endpoints (`Extensions/*Endpoints.cs`) | 4, 9b, 12, 15 |
| The global anti-forgery filter | `UseAntiforgery()`, plus `.RequireAntiforgeryToken()` on endpoints | 4, 9b, 17 |
| A CSP nonce for inline scripts | No inline scripts at all: script files only | 15b, 17 |
| Behaviour scripts in `site.js` that read the page | Islands, written in C# | 18–21 |

`site.js` is still there, for what needs no C#: the "Are you sure?" confirmations, Generate's "Working it out…",
moving flash messages to the part of the page they belong to, scrolling the admin sidebar row on a phone, and focus
(the new page's heading, or the first field with a problem).

### Rules of thumb we learned
1. **Static first.** A static page is the simplest and cheapest kind: nothing stays running between requests. Add an
   island only where reacting while you type really helps the person using the page.
2. **Choose the island by its data.** WebAssembly when the work needs only what's already on the page (the Rules
   summary). Interactive Server when it needs data that must stay on the server (the whole timetable, other schools'
   classes).
3. **The island advises; the page decides.** An island's inputs post with the static form around it, and the page
   checks and saves as before. Saving always checks again.
4. **Parameters are plain data.** They travel inside the page (base64 JSON for WebAssembly), so they are ids, text and
   small records like `Choice` and `RulesState`, never entities or services. The server writes the labels.
5. **One piece of code for both sides.** The server's first paint and the browser must agree, so they share one class
   (`RulesSummary`, `TextMatch`). Two copies of a rule drift apart (QA, B8).
6. **A fresh island on every visit.** Enhanced navigation keeps a component whose parameters haven't changed, unsaved
   changes and all. Give every island a key that's new on each request (`@key="RenderKey"` on admin pages;
   `SessionForm` makes its own).
7. **An interactive component guards itself.** The page's policy runs once; a circuit can stay open for hours. So
   `SessionFields` checks the person's rights on start and on every change, with a fresh scope (and `DbContext`) each time.
8. **Guard the first render.** It runs before loading ends, so a page waits for its data. On a page with a posted
   form, check `Loaded`: the posted model is already filled before loading ends (QA, B13).
9. **Every message belongs to its field.** `aria-describedby` names an element that is always there, empty when all is
   well (QA, B14).
10. **Test in the cheapest kind that can see it,** and wait for something positive (`data-live="on"`) before testing
    that something is absent.

### Found later: a gap in forms with a `FormName` (milestone 8)
When a posted value can't be read ("abc" in a number box), Blazor's **form mapping** (the step that fills
`[SupplyParameterFromForm]` from the post, like MVC's model binding) writes "The value 'abc' is not valid for
'DueDay'." and leaves the property empty. On a page with **one** form, that sentence reaches the `EditForm`, just as
`ModelState` errors reached an MVC view, and we swap it for ours ("Enter a whole number."). But once the parameter has
a `FormName`, as on any page with several forms, the sentence never arrives. The field is simply empty, so
`[Required]` speaks instead: "Enter the day of the month." for a box that wasn't empty (QA, W3).

The fix is a component with no markup that joins the form's validation, the same tool as step 4's
`ValidationMessageStore`. `Components/Shared/PostedValueValidator.cs` listens to `EditContext.OnValidationRequested`
and, for each field that was posted with something but came out empty, adds the mapping's sentence back:
```razor
<EditForm Model="Input" FormName="settings" …>
    <DataAnnotationsValidator />
    <PostedValueValidator Prefix="Input" />
```
`Prefix` is the property's name, because the posted fields are called `Input.DueDay`. Its partner,
`PostedInputNumber.cs`, puts the typed "1.5" back in the box rather than leaving it blank. Both are in
`Components/Pages/Admin/PaymentsSettings.razor`.

**The lesson:** a framework's defaults can differ between two set-ups that look alike. Our wording test already
posted "1.5" to Payment settings, but it only checked that no .NET phrase showed, and "Enter the day of the month." is
ours, so it passed. The QA tester noticed it was the wrong message of ours. `PlainWordingTests` now checks for
"Enter a whole number." on the named forms (`PaymentSettings_AnUnreadableNumber_GetsOneMessageInOurWords`,
`OtherNamedForms_AnUnreadableValue_GetsOneMessageInOurWords`).

### Found later: two form traps on the remove page (B6)
`Components/Pages/Admin/MemberRemove.razor` has one form, `remove-member`: a tick per role. Two things about static
forms showed up there.

**1. Blazor only takes a post for a form it renders.** When a post arrives, Blazor renders the page and looks for the
`EditForm` whose `FormName` matches the post. No such form, no handler: the answer is a bare **400 Bad Request**. So a
page that hides its form in some state breaks any post made in that state. Here: the admin clicks Remove twice, or
posts from an old tab, and the person no longer holds a role here. The fix renders an empty form of the same name, only
on a post, whose handler says what happened and goes back to Members:
```razor
@if (HttpMethods.IsPost(HttpContext.Request.Method))
{
    <EditForm Model="Input" FormName="remove-member" OnSubmit="NoOneHere" method="post" />
}
```
In MVC this never came up: a post went to the controller's `[HttpPost]` action whatever the view had shown.

**2. Nothing ticked means no model at all.** A browser posts only ticked boxes. With none ticked there's no
`Input.Roles` in the post, so form mapping (Blazor's model binding) has nothing to fill, and `Input` stays **null**,
just as on a first GET. The usual `Input ??= new() { … }` would then put back the default ticks, every role, and
remove what nobody chose. So the page tells the two apart:
```csharp
Input ??= posted ? new RemoveMemberViewModel() : new RemoveMemberViewModel { Roles = removable.ToList() };
```
The empty list reaches the service, which says "Tick the roles to remove." under the boxes. MVC's model binding
always made a model for a post action's parameter, so an empty list was the natural result there.

**The rule:** on a page with a form, ask "what if a post arrives when this form isn't shown?" and "what if the post
carries none of the model's fields?" Both are covered in `Integration/MemberRemovePageTests.cs`.

### Found later: the same two rules on the make-admin page (B6)
`Components/Pages/Admin/MemberMakeAdmin.razor` has no model at all, just a button: a plain `<form>` with
`@formname="make-admin"` and `@onsubmit`, like Members' approve form. Rule 1 still applies, because `@formname` is how
Blazor finds the handler. A second click on Make admin arrives when the page shows "already an admin here" and no
button, so that state renders the same form, empty, on a post only. The service then says "… is already an admin
here." and the page goes back to Members.

Step 22e's whitespace rule showed up twice in `Members/PeopleTable.razor` (in `SecretariArt.Client`):
- "Made admin by Eleni on 7 Dec 2026" mixes text, a name in its own `<span lang>` and a date. Each piece that needs
  its spaces is a C# string, so no space depends on how the source is laid out:
  ```razor
  @("Made admin by ")<span lang="@made.ByLang">@made.By</span>@($" on {made.On}")
  ```
- The Make admin and Remove links sit in two `@if` blocks side by side, so the space between them vanished. They're
  now in a `<span class="d-inline-flex gap-1">`: the CSS gap spaces them, whatever Razor does with the whitespace.

**The rule:** spacing between two pieces of markup comes from CSS, and spacing inside a sentence comes from C#
strings. Neither should depend on line breaks in the `.razor` file.

### Found later: the Reject pages, and an address that loses its `#` (email notifications)
The email notifications QA run (`qa/reports/2026-12-11-run.md`) found B6's rule 1 a third time, and one trap that
isn't Blazor's but sits right next to it.

**1. The Reject pages hid their form once the request was handled (E1).** Eleni opens Reject for Katerina's request
and types a reason; meanwhile another admin approves Katerina. Eleni presses Reject: the page no longer draws its
form (there's no waiting request), so Blazor found no form named `reject` and answered a bare 400. Now, on a post
only, `Components/Pages/Admin/MemberReject.razor:26` draws the same form, empty:
```razor
<form method="post" @formname="reject" @onsubmit="RejectHandledAsync"><AntiforgeryToken /></form>
```
Its handler asks the service anyway, which says "This request has already been handled.", and the page goes back to
Members. `Platform/PlatformReject.razor:24` does the same for organisation requests. One more detail: `LoadAsync` used to go
back to Members whenever the request was gone; now it does so only on a GET (line 54), because on a post the page
must stay long enough to render that form.

**2. A `#fragment` doesn't survive sign-in (E3).** The emails' "Email settings" link was `/account/profile#emails`.
The part after `#` stays in the browser: the server never sees it. So for someone signed out, the fallback policy
sent them to sign in with `ReturnUrl=/account/profile`, and they landed at the top of My account. The link is now a
real address, `/account/emails` (`Services/EmailPreferenceService.cs:178`), and a one-line endpoint sends it on to
the section after sign-in (`Extensions/AccountEndpoints.cs:30`):
```csharp
app.MapGet(EmailLinks.SettingsPath, () => Results.LocalRedirect(EmailLinks.SettingsSection));
```
MVC had the same limit (a fragment never reaches any server); there it would have been a small controller action.

**The rule:** an address you send out (in an email, a QR code, a letter) should work whole without a `#`, because
it may pass through sign-in first.

### Where to go next
- **Closing the milestone (done).** 22d: release checks (production mode locally: `/health`, the headers, WebAssembly
  under the CSP; the Docker image built in CI with both projects). 22e: the final QA run (round 37), its fixes and the
  retest. Milestone 7 is closed.
- **More islands only where they pay.** A good candidate is a list that's already on the page and today needs a
  button press to filter. A poor one is a form where post, redirect and a message work well already. Ask rule 2's
  question each time.
- **The small steps you chose next:** service refusals shown under the field they belong to, with focus moved to the
  alert for a clash; our own wording for .NET's and Identity's default messages (including the register page's
  password messages, QA B15). Both done in milestone 8 (`docs/NOTES.md`, section 8). Next is B6, removing a member
  (which also makes the "rights lost while the form is open" check testable by QA).
- **Blazor ideas we didn't need, worth knowing:**
  - **Streaming rendering** (`@attribute [StreamRendering]`) sends a page at once and fills in slow parts as they
    arrive.
  - **`InteractiveAuto`** starts an island on the server and moves it to WebAssembly once the browser has downloaded it.
  - A **WebAssembly island that calls an API** is what you'd need once an island must fetch data after the page has
    loaded. It needs an endpoint, with authorisation and rate limits, like the ones in `Extensions/`.

**Try it:** open the README's "How it's built" section and, for each island it lists, find the page that renders it
(search for `@rendermode`). For each one, say which rule of thumb decided where it runs.

## 22d. Release checks
Before closing the milestone, the app was run as it would be in production (Release build, production settings) and
checked: the headers, the islands starting under the CSP, and the 404 and 500 pages. CI built the Docker image with
both projects. Three things changed on the way.

### Static files as endpoints: `MapStaticAssets`
WebAssembly islands make the browser download .NET itself: dozens of files under `_framework/`, the biggest
(`dotnet.native.wasm`) 3.0 MB. `UseStaticFiles()` sent them as they were. `MapStaticAssets()` serves the copies the
build already compressed (that file goes as 0.98 MB with Brotli), adds ETags, and gives each file a **fingerprinted**
address (a hash of its contents in the name). The browser may keep a fingerprinted file for good: a new version has a
new address. `Program.cs`:
```csharp
app.MapStaticAssets().AllowAnonymous().DisableRateLimiting();
```
Static files are now **endpoints**, so the sign-in rules and rate limits apply to them like to any page.
`AllowAnonymous()` lets the sign-in page fetch its CSS under the "signed in" fallback policy, and
`DisableRateLimiting()` keeps one page with an island (dozens of files) from using up a visitor's allowance.
`App.razor` writes the addresses with `@Assets`, which turns a plain path into the fingerprinted one:
```razor
<link rel="stylesheet" href="@Assets["css/site.css"]" />
```
**A trade-off with the CSP.** The Blazor template also adds `<ImportMap />`, which maps module names to fingerprinted
addresses. It writes an inline `<script type="importmap">`, and our CSP refuses every inline script. Blazor finds its
`_framework` files without it, so we leave it out.

**A Development cost.** In Development, the framework normally adds a catch-all GET route so a file you add to
`wwwroot` while the app runs is still served. That route also answered `GET /account/logout` with 404 instead of 405
("this address only takes a form post", QA B5). `appsettings.json` turns the route off
(`DisableStaticAssetNotFoundRuntimeFallback: true`). The cost: a file added while the app runs isn't served until you
rebuild.

**What it replaced:** `app.UseStaticFiles()`, a middleware that ran before routing (so before sign-in), and plain
`href="css/site.css"` links.

### Something that only shows with a slow database: the signed-in 404
Signed in, a made-up address showed the friendly 404 page, but the navigation had only Home: no Schedule, Payments or
Administration, and no bell. The log had "The connection is closed" errors (17 in 20 tries).

**Why.** The 404 page is reached by re-running the request (step 1's gotchas). On that re-run, .NET 10's renderer
**doesn't wait** for components' async work: it sends what the synchronous part rendered. `MainNav` loads the person's
roles in `OnInitializedAsync`, so the page went out before the roles came back, and the queries carried on after the
request had ended, on a `DbContext` already thrown away. (The 500 page is reached by the exception handler, which
does wait, so it was fine.)

**The fix.** A middleware loads the navigation's data **before** Blazor renders, and `MainNav` takes it without
awaiting anything (`Extensions/ErrorPageExtensions.cs`, `UseErrorPageNavigation`):
```csharp
context.Items[MainNavData.ItemKey] = await MainNavData.LoadAsync(context.RequestServices, context.User, countUnread: true);
```
`MainNavData` (`Components/Layout/MainNavData.cs`) is the roles and the unread count in one record, loaded the same way
on normal pages and error pages. `MainNav.razor` checks `MainNavData.Preloaded(HttpContext)` first. In `Program.cs`
the middleware sits after sign-in (it needs the person) and after the rate limiter (a refused request costs no
queries). After: 0 errors in 20 tries.

**The lesson for tests.** The first test passed even without the fix: SQLite in memory answers at once, so the work
finished before Blazor moved on. The test (`HostingTests.ErrorPages_HaveTheFullNavigation_ForSignedInPeople`)
therefore swaps in a role lookup that waits 200 ms, as SQL Server might. It's step 22b's rule again: a test that
can't fail proves nothing. When the code awaits something, ask "what if that were slow?"

**What it replaced:** nothing like it. MVC ran the action to the end before the view rendered, and a view component
was awaited where it appeared.

### No dead controls without JavaScript
Members' role buttons and search, and Add students' name filter, work only once .NET runs in the browser. Before that,
or with JavaScript off, they were on the page but did nothing, and Enter in the filter posted the group's form. You
chose to show them only once the island is live (`Members/PeopleTable.razor`, in `SecretariArt.Client`):
```razor
@if (RendererInfo.IsInteractive)
{
    <div class="segmented" role="group" aria-label="Show">…</div>
}
```
The first paint is the plain full list, which is all those pages need to be useful. Once the filter appears, it's
marked `data-no-submit`, and `site.js` cancels Enter in it, so Enter can't add whoever is ticked. Two component tests
render each island as the server does (`isInteractive: false`) and check the controls aren't there.

**The rule:** a control that needs the browser appears only when the browser can run it. (Copy invite link is the
exception: it shows greyed out until it runs, next to the invite code, which you can read and copy by hand.)

**Try it:** run the app, open Members, and watch the role buttons appear a moment after the table. Then open
http://localhost:5100/no-such-page signed in, and check the navigation has every section and the bell.

## 22e. The final QA run
The QA tester went through the whole app once more (round 37 in `qa/TESTER.md`). What it found was fixed, retested
(`qa/reports/2026-12-03-run.md`) and milestone 7 closed. Most fixes were small, but four lessons are worth keeping.

### Razor drops the whitespace before an `@if`
The Schedule page's summary read "Mon–Sat, 09:00–21:00· every week from …": the space before "·" was gone (QA, B16).
The markup had the space at the end of a line, then an `@if` for the term's dates. Razor treats the whitespace just
before a code block as part of the layout of the source, not as text, and drops it. The fix builds the sentence as
one string in C# (`Components/Pages/Admin/Schedule.razor`), where a space is just a character:
```csharp
private string RulesSummary() =>
    $"{rules.TeachingDays.Display()}, {rules.DayStarts:HH:mm}–{rules.DayEnds:HH:mm}" +
    (rules.TermStarts is DateOnly from && rules.TermEnds is DateOnly to
        ? $" · every week from {from:d MMM yyyy} to {to:d MMM yyyy}" : "");
```
**The rule:** when text and conditions mix inside one sentence, build the sentence in C#. (`DisplayNames` does the
same for `session.When()`.) MVC's Razor views follow the same whitespace rule, so this isn't new to Blazor.

### Repeated buttons need names that tell them apart
A screen reader can list every button on a page. On My schedule that list read "Check in, Check in, Check in…", with
nothing to say which class each one was for (QA, B17). An `aria-label` gives a button a fuller **accessible name**
(what assistive technology announces) without changing what's on screen. `Components/Pages/MySchedule.razor`:
```razor
<button … aria-label="Check in to @ClassName(item)">Check in</button>
```
which a screen reader announces as "Check in to Contemporary, Tue 8 Dec 18:00". The same was done for Cancel, the
Books' "Record payment" (charge and student), the charge card's Change and Waive (`Components/Shared/ChargeCard.razor`),
and Suggest times (with `group.Title()`).

**"Label in name" (WCAG 2.5.3).** The name must *start with* the words on the button. Someone using voice control says
"click Check in": if the name were "Book Contemporary…", nothing would match. So the visible text comes first and the
detail follows.

### Hidden from the eye, not from the ear
On Schedule's week grid, a 45-minute class had room for two lines, not three (QA, B19). Blocks now come in sizes:
under 35 minutes "tiny" (the title only), 35–59 minutes "short" (the title, then "teacher · room"). The time is still
read out, and still in the block's hover title. The difference is in `wwwroot/css/site.css`:
- `display: none` removes an element for everyone, screen readers included. The extra detail lines use it, because
  the class page has them.
- **Visually hidden** (Bootstrap's `visually-hidden` class, or the same rules written out for `.week-block.short
  .wb-time`) shrinks the element to one clipped pixel: invisible, but still read. The time uses it, as do the "Clash: "
  words before the red icon in `Components/Shared/WeekGrid.razor`.

**The rule:** ask "should a screen reader still hear this?" If yes, hide it visually; if no, `display: none`.

### A trap when starting the tester: quotes in a prompt
The QA tester is started from PowerShell with its prompt as an argument. In Windows PowerShell 5.1, an argument to a
program (a "native" command, not a PowerShell one) is cut short at an inner double quote, so a prompt that quoted a
button's text arrived half-written, and the tester tested the wrong thing. The fix: write the prompt to a file and
pass the file, so no quoting is involved. (PowerShell 7 passes such arguments whole, but a file is safe in both.)

### The smaller fixes
- The Books search also matches email; its placeholder reads "Student, email or course" (B18).
- The percentage fields are named "Percentage off (%)", so the unit is in the name.
- The signed-out error pages had two H1s: the page's and `AuthLayout`'s tagline. `AnyoneLayout` now passes
  `PageHasHeading` down as a cascading value, and `AuthLayout` writes the tagline as a `<p>` there. One page, one H1.
- Left for later: B15, the register page's password messages, belongs to the "own wording" step (fixed in
  milestone 8).

**Try it:** with a screen reader (Narrator: Ctrl+Win+Enter) open My schedule as Dimitra and press Tab
through the Check in buttons. Each should be read with its class and date.

## 23. After milestone 7: a component rendered to a string (the email layout)
Email notifications step 3 gave every email a formatted HTML part. The HTML is written as a Razor component, but no
browser ever asks for it: the app renders it to a **string** and puts that string in the email. This is a Blazor
feature in its own right, and it works outside any web request (the email worker has none).

**The concept.** `HtmlRenderer` (in `Microsoft.AspNetCore.Components.Web`) runs a component once and hands back its
HTML. It's the same engine that renders our static pages, without the page around it: no request, no `HttpContext`,
no sign-in, no routing, no interactivity. Three things to know:
- **Its own services.** You give it an `IServiceProvider`. Anything the component `[Inject]`s comes from there, and
  so does the `HtmlEncoder` it uses for every `@value`.
- **The Dispatcher.** Components must run on the renderer's own thread of control, so the work goes through
  `renderer.Dispatcher.InvokeAsync(...)`. (Pages never show this: the framework does it for you.)
- **It waits.** `RenderComponentAsync` waits for the component's async work (`OnInitializedAsync` and so on) before
  returning. Compare 22d, where an error page did *not* wait.

**Where it is in our code.** The words of an email are plain data, `Services/EmailContent.cs` (greeting, paragraphs,
one link, the footer's "why" and the school). `Components/Email/EmailLayout.razor` is a normal component with one
parameter, `Content`, and `Services/EmailRenderer.cs` renders it:
```csharp
await using var renderer = new HtmlRenderer(Services, loggers);
string html = await renderer.Dispatcher.InvokeAsync(async () =>
{
    var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(EmailLayout.Content)] = content });
    HtmlRootComponent root = await renderer.RenderComponentAsync<EmailLayout>(parameters);
    return root.ToHtmlString();
});
return new EmailMessage(to, content.Subject, content.PlainText()) { HtmlBody = html };
```
`ParameterView.FromDictionary` is how you pass parameters by hand, the same job `Content="@x"` does in markup. The
plain-text part comes from `content.PlainText()`, so both parts read the same fields. `IEmailOutbox.QueueAsync`
(`Services/EmailOutbox.cs`) renders and then queues; the removal notice (`MembershipService.RemoveAsync`) uses it.
The account emails (password reset, confirmation, "you already have an account") are rendered the same way by
`AccountEmailSender` (`Services/AccountEmails.cs`), in a background service since email notifications step 9.

**Encoding, and why the renderer has its own provider.** As on our pages, `@Content.Greeting` is HTML-encoded, so a
school called `<b>Athens</b>` shows those characters rather than bold text. But the default encoder also writes every
Greek letter as `&#x3B1;`-style codes. `EmailRenderer` therefore builds a tiny provider holding just one service:
```csharp
private static readonly IServiceProvider Services = new ServiceCollection()
    .AddSingleton(HtmlEncoder.Create(UnicodeRanges.All))
    .BuildServiceProvider();
```
"All ranges" means letters of any language pass as they are; `<`, `>`, `&` and quotes are still encoded. The app's
own provider (and so every page) is untouched.

**Two Razor details in the layout.**
- `@@media` in the `<style>` block: `@` starts C# in Razor, so a CSS at-rule needs it doubled.
- Styles are written inline (`style="..."`) rather than in `site.css`: an email can't link our stylesheet, and many
  mail programs drop `<style>` blocks anyway. So the layout looks old-fashioned (tables, inline styles) on purpose.

**What it replaced.** Before, each email was one C# string (a `$"""..."""` raw string in `PasswordResetService`), plain
text only. MVC has no built-in way to render a view to a string outside a request: you'd fake an `ActionContext` and
drive `IRazorViewEngine` yourself, or add a library. In Blazor it's a supported feature of the framework.

**Tests.** `tests/SecretariArt.Tests/Services/EmailLayoutTests.cs` renders real emails: every line of the text part
appears in the HTML, typed names come out encoded, Greek stays Greek, and links start with `Email:PublicUrl`.

**Try it:** run the app, use **Forgot your password?** for `giorgos@demo.secretariart.app`, then open the newest
`.html` file in `src/SecretariArt/App_Data/mail` in your browser. Open the `.eml` beside it in a text editor to see both
parts in one message.

## 24. After milestone 7: which form was posted (email settings)
Email notifications step 5 added a third form to My account, **Emails**: one tick box per kind of email you can turn
off. It met B6's "nothing ticked means no model" rule again, with a twist that only shows on a page with several
forms. It also added a page anyone can open from an email, signed in or not.

**The concept: `_handler`.** Every `EditForm` with a `FormName` writes a hidden field into the page:
```html
<input type="hidden" name="_handler" value="emails" />
```
On a post, Blazor reads `_handler` to find the form (and its `OnValidSubmit`) to run. Usually you never look at it.
But on My account, untick every box and press Save: the browser posts `_handler=emails` and nothing else of the
form, so `Emails` stays **null**, exactly as it is when someone posts the **Profile** form above it. "Is this a
post?" can't tell the two apart: both are posts with no `Emails`. If the page treated both as "nothing ticked", a
Profile save refused for an empty first name would come back with every email box unticked, and a Save there would
turn them all off. So it asks which form was posted
(`Components/Pages/Account/MyAccount.razor:157`):
```csharp
bool emailsPosted = HttpMethods.IsPost(HttpContext.Request.Method) && HttpContext.Request.Form["_handler"] == "emails";
```
Only then does it start from an empty model ("nothing wanted"); otherwise the boxes start as stored. The tests post
`_handler` by hand to do what a browser does (`tests/SecretariArt.Tests/Integration/EmailSettingsPageTests.cs`,
`MyAccount_NothingTicked_TurnsOffOnlyWhatCanBeTurnedOff`).

**Where else in our code: a signed-out page with two ways in.** `Components/Pages/Account/TurnOffEmails.razor` is
where an email's "Turn off emails about class changes" link leads. Three things on it are worth a look:
- `@attribute [AllowAnonymous]` and `@attribute [EnableRateLimiting(...)]`: on a component, attributes work as they
  did on a controller action (section 7: "`[AllowAnonymous]` belongs to a page, not to a route").
- The token arrives two ways: in the address on a visit (`[SupplyParameterFromQuery(Name = "token")]`), and in a
  hidden field when the button posts (`[SupplyParameterFromForm]`). One line joins them:
  `Input ??= new TurnOffEmailsViewModel { Token = TokenFromLink };`. Opening the link only reads; the button acts,
  because mail scanners open every link in an email.
- B6's first rule, twice: in the "already off" and "link doesn't work" states the button is hidden, so on a post
  those states render an empty `EditForm` with the same `FormName` (lines 33–36 and 45–48). Otherwise a second press,
  or a post from a second tab, would get a bare 400.

**Not Blazor, but next to it: the one-click endpoint.** Mail programs' own "Unsubscribe" button posts to
`/emails/turn-off/one-click` from the mail provider's servers, with no page and no cookie, so it can't carry an
antiforgery token. `Extensions/EmailEndpoints.cs` is a minimal-API endpoint with `.AllowAnonymous()` and
`.DisableAntiforgery()`: safe because it ignores who is signed in and acts only on the signed token in the address.
Every other endpoint in `Extensions/` does the opposite (`.RequireAntiforgeryToken()`).

**What it replaced.** In MVC each form posts to its own action, `[HttpPost] SaveEmails(EmailSettingsViewModel model)`:
the action's name says which form it was, and model binding always makes a model, so an empty list is the natural
result. Blazor's one page with several named forms needs `_handler` to say the same.

**Try it:** sign in as Dimitra, open **My account**, untick one Email box and save: it stays unticked, and the
"Always sent" list is unchanged. Then empty her first name and press Save details: "Enter your first name." appears,
and the Email boxes below are still as she left them.

## 25. After milestone 7: two languages (Greek step 1)
The Greek milestone (`docs/plans/2026-12-11-greek.md`) puts Greek beside English. Step 1 is the groundwork: how a
request gets its language, a switch to change it, and the files that hold our words. Only the layout, navigation,
error pages and flash messages speak Greek so far; later steps translate the pages themselves.

**The concept: a culture per request, and words looked up by key.** .NET describes a language and its formats as a
`CultureInfo` ("el-GR", "en-GB"). Each request carries two: `CurrentCulture` (how dates and numbers look) and
`CurrentUICulture` (which words to use). Three pieces work together:
- **Request localisation middleware** (`app.UseRequestLocalization()`) picks the culture at the start of every
  request by asking a list of *providers* in order; the first with an answer wins. Everything later in that request,
  pages and components included, runs in that culture.
- **`.resx` files** hold the words: `SharedText.resx` (English) and `SharedText.el.resx` (Greek) side by side, each a
  list of key → text. .NET picks the file that matches `CurrentUICulture` and falls back to the English one.
- **`IStringLocalizer<T>`** reads them. The `T` is only a name tag: an empty class whose name points at the files.
  You inject it and index it by key: `T["Layout.SignOut"]` gives "Sign out" or "Αποσύνδεση". `T["Key", x]` fills
  `{0}` in the text, as `string.Format` does.

**Where it is in our code.**
- `Extensions/LocalizationExtensions.cs:28` registers it all. The providers, in order (line 43):
  ```csharp
  options.RequestCultureProviders = [new CookieRequestCultureProvider(), new LanguageHeaderCultureProvider()];
  ```
  First the `.AspNetCore.Culture` cookie (the switch sets it), then the browser's own language list
  (`Accept-Language`: Greek if Greek comes before English there), then the default, en-GB. ASP.NET Core also has a
  query-string provider (`?culture=el-GR`); we left it out, so a link someone shares opens in the reader's language.
  With `Localization:Greek` off (production until step 8) English is the only supported culture.
- `Program.cs` calls `UseSecretariArtLocalization()` **before** the error pages: a 404 page is the failed request run
  again, so it needs the culture already set to come out in Greek.
- The words: `Resources/TextAreas.cs` holds the empty classes (`SharedText`, `AccountText`, …), one pair of `.resx`
  files per area beside it. Only `SharedText` has words yet. A component asks for them like this
  (`Components/Layout/MainLayout.razor`):
  ```razor
  @inject IStringLocalizer<SharedText> T
  ...
  <a class="skip-link" href="@SkipTarget" data-enhance-nav="false">@T["Layout.SkipToContent"]</a>
  ```
  Keys are short English names, never the English sentence, so mending the English never loses the Greek.
- Counts: Greek has the same two forms as English, so a counted phrase is two keys, `Key.One` and `Key.Other`, and
  `T.Plural("Nav.NotificationsNew", unread)` picks one (`SecretariArt.Client/Text/Plurals.cs`; used in
  `Components/Layout/MainNav.razor:65` for the bell's label).
- `<html lang="@CultureInfo.CurrentUICulture.Name">` in `Components/App.razor:8`: screen readers pronounce the page
  in the right language, and CSS upper-casing drops Greek accents properly.

**The switch.** `Components/Shared/LanguageSwitch.razor` ("Ελληνικά | English", in `MainLayout` and `AuthLayout`) is
a plain form posting to `/language`, a minimal-API endpoint (`LocalizationExtensions.cs:59`). It's anonymous (the
Sign in page needs it), keeps antiforgery, goes back only to a local address (`LocalUrls`), and has its own rate limit,
`ChangeLanguage`. It writes the cookie and, signed in, saves `ApplicationUser.Language`. Signing in copies the
account's language into the cookie (`OnSignedIn`, `LocalizationExtensions.cs:142`), so every device agrees. One
exception: if the switch was pressed while signed out in the last 30 minutes (a small marker cookie), that press wins
and is saved on the account. The form has `data-enhance="false"`: a full page load, so the islands restart in the new
language.

**The WebAssembly side, and why `autostart="false"`.** An island runs .NET in the browser, which has no request and
no cookie: it has to be *told* its culture. `Blazor.start()` takes it as `applicationCulture`. Normally
`blazor.web.js` starts itself as soon as it loads; to pass an option you load it with `autostart="false"` and call
`Blazor.start(...)` yourself. The usual place is an inline `<script>` in `App.razor`, but our Content Security Policy
allows no inline scripts, so it's `wwwroot/js/site.js:113`:
```js
function startBlazor() {
    const culture = document.documentElement.lang || 'en-GB';
    window.Blazor?.start({ webAssembly: { applicationCulture: culture } });
}
```
It reads `<html lang>`, which the server wrote from the request's culture: one source of truth. In the client
project, `Program.cs` adds `AddLocalization()`, its own `Resources/` hold the islands' words (`CopyLinkButton` reads
`MembersText`), and the `.csproj` sets `BlazorWebAssemblyLoadAllGlobalizationData`: by default the browser gets
formatting data for only a few Western European languages, and Greek isn't one.

**Code that words something for someone else.** The thread's culture is the *reader's*. When Eleni's action makes a
notice for Giorgos, or a worker runs with no request at all, the thread's culture is the wrong one. So
`DisplayNames`' dates, days and money take an optional culture (`DisplayNames.Money(180m, culture)`: "€180.00" or
"180,00 €"), and without one they're always en-GB, never the thread's. Text that's stored (a charge's discount note,
keys, the solver's settings) is built with `FormattableString.Invariant(...)`, so "12.5%" never becomes "12,5%"
because a Greek page happened to run the code. And `.ToLocalTime()` (the *server's* time zone; a container is on UTC)
was replaced everywhere by `ToSchoolTime()`.

**What it replaced.** MVC has the same middleware and `IStringLocalizer`; there you'd inject `IViewLocalizer` into a
view and could let `.cshtml` files have their own `.resx`. The only Blazor-specific part is the WebAssembly start-up.
Before this step there was nothing to replace: one language, with en-GB pinned by hand in each date format.

**Tests.** `tests/.../Services/GreekResourcesTests.cs`: every English key has a non-empty Greek twin with the same
`{0}` placeholders, every `.One` has its `.Other`, and every key the code asks for exists. `Integration/LanguageTests.cs`
covers the order of providers, the switch signed in and out, sign-in and the marker, and error pages in Greek.
`TestCulture.cs` pins every test to en-GB, so a Greek laptop gives the same results as CI.

**Try it:** run the app, open Sign in and press **Ελληνικά** at the top. The tagline and blurb turn Greek (the form
itself is step 2). Sign in as Dimitra: the navigation and account menu are Greek. Sign out, switch to English, sign in
as Eleni: English. Then open `/nowhere` in each language.

## 26. After milestone 7: messages in the reader's language (Greek step 2)
Step 2 translates the account pages (Register, Sign in, confirm, the password pages, My account, the turn-off page,
Join, Register an organisation), their field messages and the account emails. Most of it is section 25 again:
`@inject IStringLocalizer<AccountText> T`, then `@T["Register.Title"]`. Two parts are new, and both are about *when*
the words are chosen.

**The concept, part 1: a validation message is chosen when it's shown.** A validation attribute is written once, in
the class, but it words its message each time a form is checked. Until now we gave it a fixed sentence:
```csharp
[Required(ErrorMessage = "Enter your city.")]
```
A C# attribute can only hold constants, so that's English for ever. The attribute has a second way in: tell it a
*type* and the *name of a static property* on it, and it reads that property every time it needs the message:
```csharp
[Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterCity))]
```
(`ViewModels/OrganizationViewModels.cs:15`). The property reads our `.resx` in the current request's culture
(`ViewModels/Messages.cs:20` and `:56`):
```csharp
private static string Text(string key) => ResourceText.Get<ValidationText>(key);
public static string EnterCity => Text(nameof(EnterCity));
```
So a Greek page's check gets "Γράψτε την πόλη.", an English page's "Enter your city.", from the same attribute.
`UpTo` and `Between` keep their `{1}` and `{2}`: the attribute fills in the numbers after reading the words.

**Why not the usual ASP.NET Core way?** MVC has `AddDataAnnotationsLocalization()`: you keep `ErrorMessage = "Key"`
and MVC looks the key up in an `IStringLocalizer` as it validates. But that lookup is part of MVC's model binding.
Blazor's `<DataAnnotationsValidator />` calls the attributes itself and never goes through it, so with Blazor the
message would stay the key (or the English). `ErrorMessageResourceType` is plain .NET (`System.ComponentModel
.DataAnnotations`), so it works in Blazor, MVC, minimal APIs and tests alike. The Greek and English text behind each
name lives in `Resources/ValidationText.resx` and `.el.resx`.

**Where else: `ResourceText`, for code that can't have a localizer injected.** An attribute isn't made by dependency
injection, so it can't `@inject` anything. Neither can static helpers such as `PasswordRules` (the form and
Identity share it). `Resources/ResourceText.cs` reads the same `.resx` files by the same keys, either in the request's
culture or in one you pass: `ResourceText.Get<EmailsText>("Greeting.Plain", culture)`. It also builds lists in a
sentence (`AndList`: "8 characters and a number" / "8 χαρακτήρες και έναν αριθμό"). Services that run inside a
request, like `MembershipService`'s join refusals, inject `IStringLocalizer<AccountText>` as a page does.

**The concept, part 2: the culture doesn't travel to background work.** The request's culture lives on the thread
that handles the request. An account email (a reset link, "confirm your address") is made *later*, in
`AccountEmailSender`, a background service that runs after the page has answered (section 23, and email notifications
step 9: so the answer takes the same time whether or not the address has an account). By then there's no request,
and `CultureInfo.CurrentUICulture` is just the server's default. So the language has to be carried by hand:
- The page writes its language into the request for the email: `Register.razor:130` passes
  `Languages.Of(CultureInfo.CurrentUICulture)` ("el" or "en"); `ForgotPassword` and `ResendConfirmation` do the same.
  It travels in `AccountEmailRequest.Language` (`Services/AccountEmails.cs:25`).
- The worker decides (`AccountEmails.cs:156`):
  ```csharp
  string language = Languages.IsKnown(user.Language) ? user.Language! : request.Language;
  ```
  The account's saved language first (the owner's decision, 14 Dec), else the page's. It's decided here, in the
  background, so looking the account up never slows the page's answer.
- Every word is then read with that culture passed in explicitly (`new Words(language)`, line 264, a small helper
  over `ResourceText`), never from the thread. `EmailContent.Language` carries it on to the footer and to
  `<html lang="@Content.Culture.Name">` in `Components/Email/EmailLayout.razor:19`. Greek emails open "Γεια σας,"
  with no name (`EmailContent.Greet`).

**What it replaced.** In MVC you'd have kept `ErrorMessage = "Key"` and turned on `AddDataAnnotationsLocalization`;
in Blazor that switch does nothing, hence the resource type and name. Background emails are the same in both: a
background service never has a request culture, in MVC or Blazor.

**One trap: apostrophes.** `@T["…"]` is HTML-encoded like any `@value`, and the encoder writes `'` as `&#x27;`. So the
raw HTML of an English page says `don&#x27;t`. A test or script that searches the HTML for "don't" must decode it
first (`WebUtility.HtmlDecode`). Browsers show it normally.

**Tests.** `tests/.../Integration/GreekAccountPagesTests.cs` opens 32 states of these pages in Greek and fails on any
word in Latin letters not on a short allowed list: it catches text nobody keyed. `PlainWordingGreekTests` posts every
account form empty and wrong from a Greek page. `Services/GreekResourcesStep2Tests.cs` checks every name an attribute
uses exists in both languages, and that the Greek account emails have no English or key left.

**Try it:** run the app, press **Ελληνικά** on Register and press **Δημιουργία λογαριασμού** with nothing filled in:
every field's message is Greek. Type `abc` as the password: "Ο κωδικός πρόσβασης πρέπει να έχει…". Then, still in
Greek, use Forgot password for `giorgos@demo.secretariart.app` and open the newest `.html` in
`src/SecretariArt/App_Data/mail`.

## 27. After milestone 7: store the facts, word them when shown (Greek step 3)
Step 3 translates the pages a student and a teacher use: Home, My schedule (the week grid, check-ins, Who's coming
with its roster, availability), My payments and the bell's page. Most of it is section 25 again (`@T["Mine.Title"]`).
The new idea is about what we keep in the database.

**The concept: store the facts, not the sentence.** Until now billing wrote each fee's words into the database:
`Description = "Acting I, December 2026"`. A stored sentence is in one language for ever, and Giorgos (Greek) and
Eleni (English) read the *same* row. So the row now keeps only the facts: the kind of charge, the course's name as
billed (the new `ItemName`), the month, the number of classes and the amount. The sentence is built each time the
charge is shown, in the reader's language. The same row reads "Year 1 – Acting (πακέτο μαθημάτων), Δεκέμβριος 2026"
on Giorgos' My payments and "Year 1 – Acting (bundle), December 2026" on Eleni's books.

**Where it is in our code.**
- `Models/ChargeText.cs:17`, one extension method:
  ```csharp
  public static string Describe(this Charge charge, CultureInfo? culture = null)
  ```
  A one-off charge (`Kind == Other`) returns its `Description` as the admin typed it: that's the school's own text,
  the same in every language. Otherwise it fills a `.resx` pattern (`Charge.Monthly`, `Charge.Bundle`,
  `Charge.PerClass` in `PaymentsText`) with the name, the month in that culture and, per class, the count and price.
- A page passes its own culture: `@charge.Describe(Culture)` (`Components/Pages/MyPayments.razor:68`). Code wording
  for someone else (a notice, an admin page not yet translated) passes nothing and gets English, never the thread's
  (section 25's rule). So: **never read `charge.Description` to show a charge; always call `Describe()`.**
- `Services/BillingService.cs` no longer builds the sentence at all: it stores `ItemName = enrolment.Course!.Name`.
  Keeping the name *as billed* matters: renaming a course later mustn't rewrite last month's books.
- The clash warning works the same way. It used to be a stored string; now `PersonalClash` (`Services/ScheduleService
  .cs:29`) keeps four facts (course, school, start, end) and `Words(culture)` makes "Clashes with Ballet at Patras
  Dance Studio (18:00–19:30)." or "Συγκρούεται με ώρα του μαθήματος Ballet στη σχολή Patras Dance Studio
  (18:00–19:30).". Same facts, so the Greek reveals exactly what the English did, nothing more.
- Enum labels follow suit: `floor.Display(culture)`, `group.Title(culture)`, `discount.Label(culture)` (formerly
  properties, now methods, because a property can't take an argument).

**The old rows: a migration that converts only what it can read back.** Charges billed before this step have the
English sentence and no `ItemName`. `Data/Migrations/20261214161429_ChargeItemName.cs:45` rebuilds, in SQL, the exact
English the old code would have written for each row (`English()`, line 21), and copies the course's name into
`ItemName` only where the stored text matches it letter for letter (case-sensitive, even on SQL Server, whose default
comparison ignores case). Then it empties `Description`. A course renamed since doesn't match, so that charge keeps
its English: better old words than wrong ones. `Down` rebuilds the sentences, so the step can be undone.

**Sorting: by the facts too.** A statement (My payments, and a student's page in the books) lists charges by
state, then date, and used to break ties by `Description`. Sorting by the *worded* text would put fees in a different order for Giorgos and Eleni ("Δεκέμβριος"
and "December" don't sort alike). So the tie-break is by stored values, compared the same way everywhere
(`BillingService.cs:795`):
```csharp
.ThenBy(c => c.Month).ThenBy(c => c.ItemName ?? c.Description, StringComparer.Ordinal).ThenBy(c => c.Id)
```
`StringComparer.Ordinal` compares character codes, ignoring the culture; the final `Id` makes the order total, so two
equal rows can't swap places between page loads.

**Text we haven't translated yet says so.** Bell notices are stored sentences, English until step 6. On a Greek page
`Notifications.razor:36` marks each one `lang="en"`, so a screen reader reads it with English pronunciation rather than
Greek.

**What it replaced.** Nothing Blazor-specific: MVC would have the same stored sentence and the same cure. In MVC the
`Describe` call would sit in a view or a display template; here it's an extension method any component can call.

**Tests.** `Integration/GreekStudentTeacherPagesTests.cs` reads 30 page states as Giorgos, Dimitra, Petros and Elena
in Greek and fails on any English word not typed by a school or person (whole words only; only one-off charges' text
is allowed through). It compares Dimitra's clash in both languages and one fee read by Giorgos and Eleni, and a last
test proves the check still catches an English role badge. `Services/ChargeTextTests.cs` covers `Describe()` and the
migration on SQLite, including a course renamed since (even only in case) left alone.

**Try it:** run the app, sign in as Giorgos, press **Ελληνικά** and open Πληρωμές: the bundle fee reads in Greek.
Sign in as Eleni (English) and open Giorgos in the books: the same fee in English. Then, as Dimitra in Greek, open
Πρόγραμμα: her Tuesday 18:00 clash is in Greek.

## 28. After milestone 7: islands in two languages, and names inside sentences (Greek step 4)
Step 4 translates the school's set-up: Members (with its remove, make-admin and reject pages), Rules, Classrooms,
Courses, Groups, Bundles, Enrolments and Settings. The pages are section 25 again. Two things are new: the
WebAssembly islands on these pages (`RulesFields` with its summary, `PeopleTable`, `StudentPicker`) now speak Greek,
and some sentences have a person's name in the middle.

**The concept, part 1: an island runs twice, so it must find its words twice.** Section 19 showed an island is
rendered on the server first (prerendering) and then again in the browser, from the same state. Its words follow the
same path:
- **Where the words live.** The island's `.resx` files sit in the *client* project (`SecretariArt.Client/Resources/
  RulesText.resx`, `.el.resx`). At build time each language's file becomes a small extra DLL, a *satellite
  assembly* (`el/SecretariArt.Client.resources.dll`). The server loads it from disk for the first paint; the browser
  downloads it with the island. `SecretariArt.Client.csproj:19` keeps only ours:
  ```xml
  <SatelliteResourceLanguages>en;el</SatelliteResourceLanguages>
  ```
  Without it, the framework's own satellites in dozens of languages would ship to every browser.
- **The same culture both times.** On the server, the request's culture (section 25). In the browser, the one
  `site.js` started .NET with, read from `<html lang>`, which the server wrote. One source, so the first paint and
  the live island never disagree ("Δευ–Τετ" doesn't flash to "Mon–Wed" as .NET starts).
- **How a component reads them:** as on the server, `@inject IStringLocalizer<RulesText> T` then `@T["Fields.Days"]`
  (`RulesFields.razor`). The client's `Program.cs` calls `AddLocalization()`, so the browser can supply it.

**Part 2: plain C# in an island has no localizer.** `RulesSummary` ("In short") is a static class, not a component:
the same code writes the server's first paint and runs in the browser on each keystroke. A static class can't
`@inject`. So the client project has `Text/Words.cs:15`, which reads a `.resx` by key, in the culture you pass or the
current one:
```csharp
Words.Format<RulesText>("Summary.Classes.Hours", c, Time(rules.DayStarts), Time(rules.DayEnds))
```
(`Rules/RulesSummary.cs:23`). This is the server's `ResourceText` (section 26) moved down a floor: the server project
references the client, not the reverse, so the code now lives in the client and `Resources/ResourceText.cs:17` just
forwards to it. One copy, used by both. Days come from the culture itself: `RulesSummary.ShortDay` asks
`DateTimeFormat.GetAbbreviatedDayName`, so Greek gives "Δευ" with no key at all.

**Part 3: a name inside a sentence.** English says "Eleni removed them on 8 Dec 2026"; the Greek we chose says
"Αφαιρέθηκε στις 8 Δεκ 2026 από τη διαχείριση (Eleni)". The name moves. And the name must carry its own `lang`
(a name typed in Greek on an English page, or the reverse), so it needs its own `<span>`. You can't simply write
`@T["…", name]`: that gives one string, with nowhere to put the span. So `Components/Shared/NamedText.razor` takes
the worded sentence with `{0}` left in it, and puts the name there:
```razor
<NamedText Text="@T["Members.RemovedBy", "{0}", removedOn]" Name="@membership.RemovedBy.FullName" />
```
(`Components/Pages/Admin/Members.razor:117`). Passing `"{0}"` as the first argument looks odd: it fills `{0}` with
itself, so only the date is filled in, and `NamedText` splits the result there. `PeopleTable` is an island, so it
can't use a server component; it does the same split inline (`SecretariArt.Client/Members/PeopleTable.razor:66`).

**Smaller things worth knowing.**
- **Confirm dialogs.** `data-confirm` is read by `site.js`, which has no `.resx`. So Razor words the whole question
  and puts it in the attribute: `data-confirm="@T["Classrooms.DeleteConfirm", classroom.Name]"`
  (`Classrooms.razor:71`). The script only shows it.
- **Services answer in the presser's language.** Six admin services inject `IStringLocalizer<AdminText>` for their
  refusals and "done" messages. Notices they send to *other* people stay English until step 6.
- **Counts with more than a number.** `T.Plural(key, n, more…)` fills `{0}` with the count and `{1}`, `{2}`… with the
  rest (`Text/Plurals.cs`).

**What it replaced.** MVC had no islands: everything was rendered once on the server, so a view's `IViewLocalizer`
was enough. Satellite assemblies were there too, but only on the server. The "Rules summary" was JavaScript before
section 19; translating it then would have meant a second copy of every word in a `.js` file. Now it's one `.resx`.

**Tests.** `tests/.../Components/GreekIslandsTests.cs` renders each island in Greek with bUnit (the test base,
`WebAssemblyIslandTest`, now calls `AddLocalization()`): the summary follows a ticked day, the filters still filter,
and a server message stays under its field. `Integration/GreekAdminSetUpPagesTests.cs` reads 39 page states as Eleni
in Greek, confirm texts included. Its allow-list lets through only what was typed: whole names, and first names only
for the school's own people, so the platform admin (called "Platform Admin") can't hide an untranslated "Admin".

**Try it:** run the app, sign in as Eleni, press **Ελληνικά** and open Κανόνες. Untick a day: "Με λίγα λόγια" changes
at once, in Greek. Open Μέλη and type in the search box. Then Αίθουσες, press **Διαγραφή** on a room and read
the question (then cancel).

## 29. After milestone 7: a sentence kept as its facts (Greek step 5)
Step 5 translates the rest of the admin side: the schedule editor, Generate and the draft, the payment pages (with
the `CoursePrices` island) and the platform admin's pages. Most of it is section 25 again. The new idea is section 27's
"store the facts" made general, so it works for any sentence, not just a charge.

**The concept: a phrase.** When Eleni drags a class into a busy room, `ScheduleChecker` says why it can't go there.
That used to be a finished English string. But the draft keeps its reasons in the database, and Eleni and a
Greek-reading co-admin open the *same* draft. So a reason is now a **phrase**: a key from `ScheduleText.resx` plus a
list of arguments, each saying what *kind* of fact it is. A room's name stays as typed; a day, a duration or a count
is worded in the reader's language when shown. One phrase can even hold another ("The room is taken: {the other
class}").

**Where it is in our code.**
- `Models/Phrase.cs:13`, a record with a key and its arguments:
  ```csharp
  Phrase.Of(RoomTaken, PhraseArg.Name(room.Name), PhraseArg.Of(Describe(context, other)))
  ```
  (`Services/ScheduleChecker.cs:99`; `RoomTaken` is the key `"Check.RoomTaken"`). `phrase.Words(culture)` fills the `.resx` pattern for that reader.
- The checker's answer is now `ScheduleCheck(Ends, IReadOnlyList<Phrase> Problems, IReadOnlyList<Phrase> Warnings)`
  (`ScheduleChecker.cs:41`), and the page words them: `@problem.Words(Culture)`
  (`Components/Pages/Admin/ScheduleEdit.razor:43`).
- A draft stores each reason as JSON in `DraftGap.Wording` (`{"Key":"Gap.NoRooms","Args":[]}`), read back with
  `gap.Why()` (`Models/Scheduling.cs:131`). The draft page (`ScheduleDraft.razor:92`) has three cases: a phrase, worded
  for you; an old English reason, shown with `lang="en"`; or nothing it can read, which says "Generate the draft again
  to see why." rather than showing a key or an error page.

**Old drafts: convert only what you can be sure of.** As in section 27, the migration (`Data/Migrations/
20261214183955_DraftGapWording.cs`) turns old English back into facts only where it can prove the words. Just two old
reasons never vary ("There are no classrooms yet…", "ran out of time…"), so only those become phrases. The rest
contain names and times that can't be parsed back safely, so they stay English until the next Generate replaces the
draft.

**Words for a script come from the page.** Pressing Generate shows "Working it out…" while the solver runs. That
text was written in `site.js`, which has no `.resx`. Now the button carries it, worded by Razor
(`ScheduleGenerate.razor:68`):
```razor
<button type="submit" class="btn btn-primary generate-button" data-working="@T["Generate.Working"]">
```
and `site.js` only copies `data-working` into the button. It's the same trick as `data-confirm` in section 28.

**What it replaced.** Nothing Blazor-specific. In MVC, the checker's strings would have gone to `ModelState` or
`TempData` already worded, with the same problem: one language, fixed when the sentence was made.

**Tests.** `Integration/GreekTimetablePaymentPagesTests.cs` reads the timetable, payment and platform pages in Greek
with the "no English left" check: a clash refused, a class saved with a note, refused payment forms, a flagged
organisation name and an unreadable draft reason. `Services/DraftGapWordingTests.cs` runs the migration's SQL on
SQLite, both ways.

**Try it:** run the app, sign in as Eleni, press **Ελληνικά**, open Πρόγραμμα and move a class into a room that's
already in use: the refusal is in Greek. Press **English** and try again: the same facts, in English.

## 30. After milestone 7: words for a reader you haven't met yet (Greek step 6)
Step 6 puts bell notices in each person's own language. When Eleni moves Acting I's Tuesday class, Giorgos reads
the notice in Greek and Maria in English, from one press of Save.

**The concept: hand over a recipe, not a sentence.** The service that moves the class knows the facts (the group,
the old and new times, the room) but not who reads Greek. `NotificationService` knows the readers but not the facts.
So the service passes a **function**: "give me a culture and I'll give you the sentence". In C# that's a
`Func<CultureInfo, string>`, a value you can hold and call later, written as a lambda (`c => …`, "for a culture
`c`, this text"). Our wrapper for it is `Wording`.

**Where it is in our code.**
- `Services/Wording.cs:16`, the whole idea in two lines:
  ```csharp
  public static Wording Of(Func<CultureInfo, string> words) => new(words);
  public string In(CultureInfo culture) => _words(culture);
  ```
- A caller, `Services/ScheduleService.cs:121`, for a new class:
  ```csharp
  (school, c) => ResourceText.Format<NotificationsText>("Notice.Class.New", c, school, group.Title(c), session.When(c), room.Name)
  ```
  Every fact is worded with `c`: the group's title, the day and times. The room's name stays as typed.
  (`NotifyAsync` at line 307 wraps it in `Wording.Of`.)
- `Services/NotificationService.cs:65` looks up everyone's saved language in one query (`CulturesAsync`, line 218),
  then line 74 calls the recipe once per person and stores the result with its language:
  ```csharp
  Text = DisplayNames.Truncate(notice.Text.In(culture), TextLimits.Long), Language = Languages.Of(culture),
  ```

**How it differs from section 29.** A `Phrase` is stored as facts and worded each time it's shown, because two
admins open the same draft. A notice belongs to one person, and the owner wanted it kept as written. So a `Wording`
is called once, when the notice is made, and only the finished text is stored. Nothing is worded again later.

**`lang` from the data, not a guess.** `Notifications.razor:37` marks each notice with its language when it
differs from the page's (`TextLanguage`, line 61), so a screen reader reads Greek with a Greek voice on an English
page. Step 3 guessed from the letters; now it reads the stored `Notification.Language`. Old notices have none and
were written in English.

**What it replaced.** Nothing Blazor-specific. In MVC we'd have passed the same finished English string; the
lambda is plain C#, and works the same in a controller, a page or the hourly billing worker.

**Tests.** `Services/GreekNoticesTests.cs` saves one class move with Giorgos set to Greek and Maria to English,
then reads both notices. `Integration/GreekBellPageTests.cs` opens the bell page with old and new notices and checks
each one's `lang`.

**Try it:** as Giorgos, press **Ελληνικά**. As Eleni (in English), move one of Giorgos' classes to another time.
Giorgos' bell says «… μεταφέρθηκε. Πριν: … Τώρα: …»; the class's teacher, who never chose a language, reads it in
English. Giorgos' older notices stay English, marked as such.

## 31. After milestone 7: a language that travels with the data (Greek step 7)
Step 7 puts notification emails in each person's language. One class move: Giorgos' email in Greek, Maria's in
English, from one press of Save, as their bells already were.

**The concept: the reader's language is data, not context.** On a page, the language comes from the request: the
culture cookie sets `CultureInfo.CurrentUICulture` and `T["…"]` reads it. An email is different. It waits in the
outbox, and the worker that sends or merges it runs later with no request and no reader. So the language must be
**stored with the thing it belongs to**, and every bit of wording reads it from there, never from the thread.

**Where it is in our code.**
- `Services/NotificationService.cs:118` words each person's email in their own culture, then line 135 stores it
  in the email:
  ```csharp
  var texts = notices.ToDictionary(n => n.UserId, n => n.Text.InEmail(cultures[n.UserId]));
  …
  Language = Languages.Of(culture),
  ```
- `Services/EmailDigest.cs:70`, the worker merging three class changes, takes the language from the newest one:
  ```csharp
  string what = ResourceText.Plural<EmailsText>("Digest.Changes", changes.Count, newest.Culture);
  ```
- `Services/Wording.cs:26`: a bell and its email may differ. "It's in your Schedule." makes sense on the bell, but
  the email has a button for that, so the caller passes two recipes, `Wording.Of(bell, email)`, and
  `InEmail` (line 34) picks the email's. Step 6's version searched the English text and cut the words out, which
  can't work in Greek.
- `Services/RemovalNotice.cs:43`: the removal notice is now facts (school, roles, groups, check-ins, what's owed)
  with `Email(culture)`, so `AddAsync` takes the email as a `Func<CultureInfo, EmailContent>`, the same recipe idea
  as section 30.

**What it replaced.** Nothing Blazor-specific. In MVC we'd have the same problem with `IStringLocalizer` in a
background service: it reads the thread's culture, which in a worker is whatever the machine says. Passing the
culture explicitly (`ResourceText.Format(key, culture, …)`) works anywhere.

**Tests.** `Services/GreekEmailsTests.cs`: one class move, one email per language, both parts;
`AWorkerRunningInGreek_StillWritesEnglishToAnEnglishReader` sets the worker's thread to Greek on purpose and checks
that nothing leaks. `Integration/GreekTurnOffFlowTests.cs` follows a Greek email's turn-off link.

**Try it:** as Giorgos, press **Ελληνικά**. As Eleni (in English), move one of his classes. In the Pickup folder,
Giorgos' `.eml` reads «Athens Drama School: άλλαξαν οι ώρες μαθημάτων σας», from «Athens Drama School μέσω
SecretariArt», greeting «Γεια σας,»; Maria's is in English.

## 32. After milestone 7: guard on the last thing loaded (Greek step 8)
Step 8 switched Greek on everywhere after a QA run in both languages. Most of its fixes were wording. One was a
Blazor lesson, and an old one coming back a fourth time: QA's L12, a 500 on My account in either language.

**What happened.** The tester left My account open for about nine minutes, then saved the email settings: an error
page. ASP.NET Core Identity re-checks the sign-in cookie against the account every two minutes (the *security stamp
validator*: has the password changed since this cookie was made?). To check, it loads the account into the request's
database context. The page then asks for the same account, EF finds it already in memory, and the `await` finishes
**at once**, without pausing.

**The concept: the first render comes at the first real pause.** Section 6 said Blazor renders a component once "as
soon as `OnInitializedAsync` first awaits something". More exactly: at the first `await` that actually has to wait.
An `await` on something already finished just carries on. So *which* line the first render lands on can change from
one request to the next. Usually it's the account lookup, and the page's `@if (user == null) { return; }` covered it.
After nine minutes the account came from memory, the first pause moved to the email choices, and the page rendered
with `user` set but the email form's `EditContext` not yet made. `<EditForm>` with no model or context throws. In
static rendering that first render never reaches the browser, but an exception in it is still a 500.

**Where it is in our code.**
- `Components/Pages/Account/MyAccount.razor:28`, the guard now waits for everything:
  ```razor
  @if (!loaded || user == null)
  {
      return;
  }
  ```
- Line 177, the last line of `OnInitializedAsync`, after both forms' contexts exist: `loaded = true;`
- The rule to take away: guard on a flag set at the **end** of loading, not on the first thing loaded. The admin
  pages already do this (`@if (!Loaded || Input == null)`, B13 in section 17).

**What it replaced.** Nothing. An MVC action ran to the end before its view was drawn, so a view never saw half its
data.

**Tests.** `Integration/MyAccountAfterAWhileTests.cs` moves the clock past the re-check and makes the email choices
slow (SQLite answers at once, as SQL Server doesn't), then opens and posts every form of My account in English and in
Greek. Without the flag it gives the same 500 QA saw.

**Try it:** as Giorgos, open **Ο λογαριασμός μου**, wait more than two minutes (the re-check's interval), and save the
email settings: «Οι ρυθμίσεις email σας αποθηκεύτηκαν.», no error.

## 33. After milestone 7: a file to download from a static page (calendar step 1)
Calendar step 1 adds "Download for your calendar" to My schedule's Week tab: an `.ics` file of your classes, for your
phone's or computer's calendar. Most of the step is plain C# (an iCalendar writer and a service, see
`docs/NOTES.md` section 11). The Blazor part is small: how a page built from components hands out a file.

**The concept: a component renders HTML, an endpoint answers with anything.** A Razor component's job is to
produce a page. A file isn't a page, so the file comes from a minimal-API endpoint, and the page only links to it.
The link has to stay an *ordinary* link. Since step 17 Blazor's enhanced navigation catches clicks on links, fetches
the address itself and swaps the answer into the page as if it were HTML. That's what we want for pages, never for a
file. So the link says it twice: `download` tells the browser to save what comes back, and `data-enhance-nav="false"`
tells Blazor to keep its hands off (as the skip link does, section 17).

**Where it is in our code.**
- `Components/Pages/MySchedule.razor:172`, the link:
  ```razor
  <a class="btn btn-outline-primary" href="@CalendarHref" download data-enhance-nav="false" aria-describedby="calendar-copy">
  ```
  Line 346 makes `CalendarHref` relative (`schedule/calendar.ics`), like the tabs' links, because `App.razor` sets
  `<base href="/" />`.
- `Extensions/MyScheduleEndpoints.cs:32`, the endpoint, signed in only (`.RequireAuthorization()`), reading the
  person from their own session and nothing from the address:
  ```csharp
  http.Response.Headers.CacheControl = "no-store";
  return Results.File(new UTF8Encoding(false).GetBytes(file), "text/calendar; charset=utf-8", "secretariart-classes.ics");
  ```
  The third argument is the file name the browser saves it as. `no-store` keeps someone's timetable out of a shared
  computer's browser cache. `UTF8Encoding(false)` writes no byte-order mark, which some calendar apps show as a
  stray character.
- Line 422 of the page: the card shows only when `ICalendarService.HasEventsAsync` says the file would hold
  something, so nobody downloads an empty calendar. (Since step 2 it also shows for someone who has a subscription
  link, so they can still turn it off; the download part keeps this rule.)

**What it replaced.** In MVC this would be a controller action returning `File(bytes, "text/calendar", name)`, and
the view an `<a asp-action="Calendar">`. `Results.File` is the minimal-API twin of that `FileResult`. The only new
thing is enhanced navigation, which MVC never had.

**Tests.** `Integration/CalendarDownloadTests.cs`: the answer is `text/calendar`, `no-store`, with the person's own
classes; signed out it asks to sign in; the card is there for Giorgos and missing when the file would be empty; a
Greek file has no English left. `Services/CalendarServiceTests.cs` (24 tests) reads the file back with Ical.Net.

**Try it:** as Giorgos (Greek), open **Πρόγραμμα**, scroll to «Οι ώρες μαθημάτων σας στο ημερολόγιό σας» and press
«Λήψη για το ημερολόγιό σας». Open the file in a text editor: «SecretariArt: Τα μαθήματά μου», one `VEVENT` per
class, each with `RRULE:FREQ=WEEKLY;UNTIL=…`.

## 34. After milestone 7: one island on two pages, and buttons with a limit of their own (calendar step 2)
Calendar step 2 adds a private subscription link to My schedule's calendar card: copy it, open it in a calendar app,
make a new one, turn it off. The security decisions are in `docs/NOTES.md` section 11. Two Blazor lessons come
with it.

**The concept (1): a component grows by optional parameters.** "Copy link" is the same WebAssembly island as Members'
"Copy invite link" (section 20). Rather than a second, nearly identical component, `CopyLinkButton` gained
parameters that each have a default, so Members, which passes none of them, works exactly as before:
- `Label`, `DoneLabel`, `PromptLabel`: the page's own words. When they're null the button uses its own invite-link
  words (`??`).
- `LiveOnly`: render *nothing* until the island runs in the browser, instead of a disabled button. On My schedule the
  link also sits in a read-only box, so someone without JavaScript copies it by hand and never sees a dead button.
- `Class` and `DescribedBy`: the look, and the hint a screen reader reads with the button.

**Where it is in our code.**
- `src/SecretariArt.Client/Members/CopyLinkButton.razor:14`, the `LiveOnly` rule:
  ```razor
  @if (!LiveOnly || RendererInfo.IsInteractive)
  ```
  Line 17 adds `data-live="on"` once it runs, so tests know when to click.
- `Components/Pages/MySchedule.razor:130`, the island on its new page:
  ```razor
  <CopyLinkButton @rendermode="InteractiveWebAssembly" @key="renderKey" Link="@feedAddress" LiveOnly="true"
                  Class="btn btn-outline-primary" DescribedBy="calendar-link-private"
                  Label="@T["Calendar.Card.Link.Copy"]" DoneLabel="@T["Calendar.Card.Link.Copied"]" ... />
  ```
  The words are looked up on the server, in the page's language, and travel to the browser as plain strings: the
  island needs no resource file of its own for them. `renderKey` (line 354) is new for every request, so after
  "Make a new link" enhanced navigation starts the island afresh with the new address instead of keeping the old one.

**The concept (2): a button that posts somewhere else.** A rate limit on a Blazor page (`[EnableRateLimiting]`)
covers every form posted *to that page*, because the page is one endpoint. "Make a new link" and "Turn off" need a
strict limit (each breaks the old link in every calendar), but My schedule's own forms (`book`, `cancel-booking`,
`remove-availability`, lines 36–38) must not share it. So the two buttons are plain `<form action="…" method="post">` with `<AntiforgeryToken />`, posting to
minimal-API endpoints that carry their own policy.

**Where it is in our code.**
- `Components/Pages/MySchedule.razor:118`: `<form action="@MakeAction" method="post">`; `MakeAction` (line 347) is
  `CalendarFeedEndpoints.MakePath` made relative, like `CalendarHref`.
- `Extensions/CalendarFeedEndpoints.cs:73`, the endpoint:
  ```csharp
  app.MapPost(MakePath, async (HttpContext http, ICalendarFeedService feeds, FlashMessageService flash) => { ... })
      .RequireAuthorization()
      .RequireAntiforgeryToken()
      .RequireRateLimiting(RateLimitPolicies.CalendarLink);
  ```
  It reports through the flash cookie and redirects back to `/schedule#calendar-title`, the usual post/redirect/get.
  No `FormName`, no `[SupplyParameterFromForm]`: the buttons send nothing but the antiforgery token, because the
  link can only ever be the signed-in person's own.

**What it replaced.** In MVC a partial view with its own `<form asp-action>` posting to a separate controller action,
each action with its own `[EnableRateLimiting]`. In MVC that came for free, since every action is its own endpoint.
In Blazor a page's forms all share the page's endpoint, so a separate limit means a separate endpoint.

**Tests.** `Integration/CalendarFeedTests.cs` presses the real buttons (make, new, turn off; a fetch with no cookie;
the old link 404 like a made-up one; the Greek card has no English left; the log holds no token).
`Integration/CalendarFeedLimitTests.cs` covers the per-link, per-address and per-person limits and the removal rule.
`Components/CopyLinkButtonTests.cs` keeps Members' button as it was.

**Try it:** as Giorgos (Greek), open **Πρόγραμμα**, press «Δημιουργία συνδέσμου συνδρομής», then «Αντιγραφή
συνδέσμου» and paste the address into a private browser window: the calendar file, with no sign-in. Press «Νέος
σύνδεσμος» and open the old address again: the site's ordinary 404.

## 35. After milestone 7: a setting on a page, and a job that waits for 02:00 (clean-up step 2)
Clean-up step 2 removes accounts nobody confirmed, after 14 days, every night at 02:00 Athens time. The rules and the
reasons are in `docs/NOTES.md` section 12. Two lessons come with it, one Blazor, one ASP.NET Core.

**The concept (1): a component can read settings itself.** The "14 days" must be the same number the clean-up uses,
so it comes from the `Accounts` settings section, not from the words. Settings are bound once to a plain class
(`AccountCleanupSettings`) and handed out as `IOptions<T>`. A component asks for it with `@inject`, just as it asks
for a localizer, and reads `.Value`.

**Where it is in our code.**
- `Extensions/ServiceCollectionExtensions.cs:133`, binding the section and checking it when the app starts:
  ```csharp
  services.AddOptions<AccountCleanupSettings>()
      .Bind(configuration.GetSection(AccountCleanupSettings.Section))
      .Validate(s => s.UnconfirmedDays >= 1, "Accounts:UnconfirmedDays must be at least 1.")
      .ValidateOnStart();
  ```
  `ValidateOnStart` means a bad value stops the app at once, not at the first sign-up.
- `Components/Pages/Account/Register.razor:14` and `:32`:
  ```razor
  @inject Microsoft.Extensions.Options.IOptions<AccountCleanupSettings> Cleanup
  <p class="text-muted">@T.Plural("CheckEmail.RemovedAfter", Cleanup.Value.UnconfirmedDays)</p>
  ```
  `T.Plural` picks "day" or "days" (section 25). `ResendConfirmation.razor:52` does the same, and so does the
  confirmation email (`Services/AccountEmails.cs:245`), which has no page around it, so the number is passed in.

**The concept (2): a background job that waits for a time of day.** A `BackgroundService` is a class the host starts
with the app and stops with it. Ours doesn't tick every hour like `BillingWorker`. It works out when the next 02:00
in Athens is, waits until then, runs, and works it out again. The wait goes through the app's `TimeProvider`, so a
test can move a `ManualClock` forward a whole night in a line of code.

**Where it is in our code.**
- `Services/UnconfirmedAccountCleanup.cs:131`, `NextRun`: the next 02:00 in school time, as a UTC moment. Line 163
  waits for it:
  ```csharp
  await Task.Delay(wait, clock, stoppingToken);
  ```
- Line 172, the catch that keeps the job alive:
  ```csharp
  catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
  ```
  "Unless the app is stopping, log it and try again next night." `Services/BillingWorker.cs:33` now says the same:
  it used to let every `OperationCanceledException` through, and a database timeout is one of those, so a slow
  night could end the job.

**What it replaced.** Nothing from MVC. In an MVC view you'd also `@inject IOptions<T>`, or the controller would put
the number in the view model; and background jobs were the same `BackgroundService` there. This step only shows
both from a Blazor page.

**Tests.** `Services/AccountCleanupWorkerTests.cs` checks 02:00 every night for a year, across both clock changes,
and that a failed run doesn't stop the next. `Integration/AccountCleanupTests.cs` checks who goes and who stays, the
migration's SQL against the code, and the sentence on both pages and in the email, in both languages.

**Try it:** sign out, press **Ελληνικά** and create an account with a new address. Under «Ελέγξτε το email σας»:
«…μέσα σε 14 ημέρες, η εγγραφή διαγράφεται…». The newest `.eml` under `src/SecretariArt/App_Data/mail` says the same.

## 36. After milestone 7: one line, two pages, and a 404 that tells nothing (membership history step 4)
Step 4 adds a person's History page: their roles at the school, then every change, newest first. The design choices
are in `docs/NOTES.md` section 13. Two Blazor lessons come with it, and one CSS trap.

**The concept (1): a display component that turns facts into words.** Step 5's school-wide "Member changes" list will
show the same events as this page. Rather than word them twice, one small component takes one event (a plain record of
facts: kind, role, time, who) and renders its sentence in the page's language. Both pages put it in their own list;
neither knows how an event is worded. It is the same idea as `<RoleBadge>` (section 6), only with more rules inside.

**Where it is in our code.**
- `Components/Shared/MembershipEventLine.razor`: two parameters, the event and who is reading:
  ```razor
  [Parameter, EditorRequired] public MembershipHistoryEntry Event { get; set; } = default!;
  [Parameter] public string? Me { get; set; }
  ```
  `Who()` (line 59) decides what follows the time: "by you" when `Event.ById == Me`, "by {name}" through
  `<NamedText>` (line 25, section 28), or "when SecretariArt approved the school" for a school's first admin
  (line 68), whatever the event records. A turn-down's reason (line 35) goes in as `@T["Members.Reason", Event.Reason]`:
  Blazor encodes it, so whatever an admin typed shows as text, never as markup.
- `Components/Pages/Admin/MemberHistory.razor:89`, the page using it inside a small `RenderFragment` helper (section 14's
  trick), called once for recorded events and once for the old ones under their note:
  ```razor
  <MembershipEventLine Event="entry" Me="@me" />
  ```

**The concept (2): a 404 that gives nothing away.** `Navigation.NotFound()` (section 10) answers 404 from a component.
The new part is *what you read before calling it*. If the page loaded the person first and only then checked their
membership, a name in the title or a different page could tell an Athens admin that a user id exists
at Patras. So the service reads this school's membership rows first and returns null when there are none, before it
reads the name or any event.

**Where it is in our code.**
- `Services/MembershipHistoryService.cs:39`: `if (rows.Count == 0) { return null; }`, with the name taken from those
  same rows.
- `Components/Pages/Admin/MemberHistory.razor:96`, in `LoadAsync` (the page inherits `OrganizationPage`, section 9):
  ```csharp
  history = await History.GetPersonAsync(OrganizationId, UserId);
  if (history == null)
  {
      Navigation.NotFound();
      return;
  }
  ```
  The page's first line, `@if (!Loaded || history == null) { return; }`, means nothing of the person is ever drawn.

**What it replaced.** In MVC, a partial view (`_MembershipEvent.cshtml`) rendered with `<partial model="…">` from two
views, and `return NotFound()` in the controller action. A component is the partial's replacement, with typed
parameters the compiler checks.

**The CSS trap.** Each History, Make admin and Remove button in the people table carries its person's name in a
`visually-hidden` span, for screen readers. Bootstrap hides it with `position: absolute`, and an absolute element is
placed against the nearest *positioned* ancestor. The table's scroll box (`.table-responsive`) wasn't positioned, so
on a phone those spans sat outside it and widened the whole page. `wwwroot/css/site.css:132` makes it
`position: relative`. The same file (line 137) lets the three buttons wrap below 992px.

**Tests.** `Components/MembershipEventLineTests.cs` words every kind in both languages and checks who is named (you,
an admin, nobody from the platform) and that a reason with markup stays text. `Integration/MemberHistoryPageTests.cs`
checks the order, the old rows under their note, that a Patras-only person and a made-up id give the same page word for
word, that teachers, students and Patras' admin are refused, and the History links on Members.

**Try it:** as Eleni, open **Members** and press **History** on Giorgos' row: his request and approval, newest first,
under the note about earlier changes (the demo's rows are filled in, section 13 of the notes). Press **Ελληνικά** and
open Eleni's own History: «Ορίστηκε πρώτος διαχειριστής της σχολής», then «… · όταν το SecretariArt ενέκρινε τη σχολή».

## 37. After milestone 7: pages you move through by links, and a header the page sets (membership history step 5)
Step 5 adds Member changes: every change to anyone's roles at the school, newest first, 50 a page, with a search by
name. The design is in `docs/NOTES.md` section 13. The search box is a GET form, exactly like Enrolments' (section 12):
no `@formname`, no anti-forgery token, the words go in the address. Two new lessons, and one more whitespace trap.

**The concept (1): paging with plain links, by "where to start".** A static page can't keep "which page am I on"
anywhere but the address. So the Newer and Older buttons are ordinary `<a href>` links, and each carries the last
event it showed: `?older=638712345678901234-412` is "the 50 older than event 412, recorded at that moment" (the long
number is the time in ticks, .NET's count of 100-nanosecond steps). The page reads it back with
`[SupplyParameterFromQuery]`, as Enrolments reads `?search=`. No JavaScript, so it works with scripts off, and a page
can be bookmarked.

**Where it is in our code.**
- `Components/Pages/Admin/MemberChanges.razor:99-101`, three values from the address:
  ```csharp
  [SupplyParameterFromQuery(Name = "q")] private string? Search { get; set; }
  [SupplyParameterFromQuery(Name = "older")] private string? OlderThan { get; set; }
  [SupplyParameterFromQuery(Name = "newer")] private string? NewerThan { get; set; }
  ```
  `[SupplyParameterFromQuery]` only binds; it can't refuse a bad value. So the page takes strings and line 126 parses
  them with `ChangesCursor.Parse` (`Services/MembershipHistoryService.cs:45`): anything that isn't two plain numbers
  gives null, and null means "start at the newest". A typed-in `?older=abc` shows the first page, never an error.
- Line 132, `Url(...)`, builds each link's address, keeping the search: `?q=petros&older=…`. Lines 81 and 87 use it,
  with `rel="prev"` and `rel="next"` so a screen reader and the browser know which way they go.
- `Services/MembershipHistoryService.cs:190`, `After(...)`: "strictly older than (time, id)" is
  `e.At < at || (e.At == at && e.Id < id)`. The id breaks ties between events at the same moment.

**The concept (2): a response header from a page.** A static page can reach the HTTP response through the
`HttpContext` cascading parameter (section 1) and set headers before the HTML goes out. These pages show people's
names and admins' notes about them, so they tell browsers and proxies to keep no copy.

**Where it is in our code.** `Components/Pages/Admin/MemberChanges.razor:123` (and `MemberHistory.razor:103`):
```csharp
HttpContext.Response.Headers.CacheControl = "no-store";
```
Why say it when the response already carried "no-cache, no-store"? That came from the anti-forgery token in the
layout's forms, not from anyone deciding it. The test that checks the header could never have failed, so it proved
nothing. Now the page decides, and the test asks for exactly `no-store`.

**One more whitespace trap.** The "no matches" line is a sentence, then a space, then a "Show every change" link.
Section 22e's rule says Razor drops whitespace next to code, and here even `<text> </text>` came out empty. Line 51
writes the space as a C# string, which Razor always keeps:
```razor
<NamedText Text="@T["Changes.NoMatches", "{0}"]" Name="@term" />
@(" ")<a href="@Url()">@T["Changes.ShowAll"]</a>
```

**What it replaced.** In MVC, the controller action would take `string? older` as a parameter and pass the links in a
view model; `Response.Headers` was set in the action. The paging idea (often called "keyset" or "cursor" paging) is
not Blazor's: it's about the query, and works the same anywhere.

**Tests.** `Services/MemberChangesTests.cs`: 50 a page in time-then-id order, an event added between two pages neither
repeats nor skips a row, the search in Greek without accents, never who decided or the reason, a search matching
thousands of people, and another school's cursor. `Integration/MemberChangesPageTests.cs`: the links work without
JavaScript, bad cursors give the top page, a long search is cut, only this school's admins get in, and both history
pages send `no-store`.

**Try it:** as Eleni, open **Members** and press **Member changes**. Type `  GIORGOS   alexiou ` (capitals, extra
spaces): Giorgos Alexiou's changes, and the box shows `GIORGOS alexiou`. Then type `xyz`: "No changes for anyone
matching "xyz"", with the link back. On a long list, press **Older**, then **Newer**, and watch the address.

## 38. After milestone 7: the order of an `else if`, and an island styled by the page (membership history step 6)
Step 6 was the QA run for the whole milestone (`qa/reports/2026-12-28-run.md`) and its fixes. What the run found, and
why one finding (H3) needed no change, is in `docs/NOTES.md` section 13. Two small lessons come with the fixes.

**The concept (1): in an `@if … else if` chain, the order is the rule.** Razor runs the first branch whose test is
true and skips the rest, exactly as C# does. Members' Removed list asked "did *I* remove them?" and then "who removed
them?", but never "did they remove *themselves*?". So an admin who took off their own Admin role read "Removed … by
{their own name}" (H1). The fix is two new branches, put *first*, because they're the most specific: "it was me, on my
own row" must win over "it was me", and "it was them" over "someone named".

**Where it is in our code.** `Components/Pages/Admin/Members.razor:242`, the Removed list:
```razor
else if (membership.RemovedById == membership.UserId && membership.UserId == me)
{
    @T["Members.Removed.WhenYourself", when]
}
else if (membership.RemovedById == membership.UserId)
{
    @T["Members.Removed.WhenThemselves", when]
}
else if (membership.RemovedById == me) ...
```
Line 119 does the same for a waiting request from someone removed before. The words now match History's
`MembershipEventLine` (section 36): "Removed themselves on {date}", in Greek «Αποχώρησε στις {date}».

**The concept (2): an island wears the page's stylesheet.** The People table is a WebAssembly island (section 20),
built in `SecretariArt.Client`, but its HTML lands in the same page as everything else, so the server's
`wwwroot/css/site.css` styles it like any other markup. No CSS travels with the island. To give one search box more
room without changing every other (H2), the island adds a second class, and the stylesheet says what it means.

**Where it is in our code.**
- `src/SecretariArt.Client/Members/PeopleTable.razor:29`: `<label class="search-box search-box-wide">`.
- `src/SecretariArt/wwwroot/css/site.css:516`: `.search-box-wide { min-width: 21rem; }`, and at lines 593–594, inside
  the phone-width rule, a little less padding and smaller type, so the Greek hint fits there too.

**And one that isn't Blazor: search word by word.** Member changes now splits the search into words and keeps a person
only if every word is in their first or last name (`Services/MembershipHistoryService.cs:126-128`, `words.All(...)`),
so "Last First" works as well as "First Last" (H4).

**What it replaced.** In MVC the `@if … else if` chain looks the same in a `.cshtml` view, and the extra class would
go on a tag helper's markup. Nothing here is new to Blazor; it's here because the bugs were.

**Tests.** `Integration/MemberRemoveAdminPageTests.cs:137` reads Members in both languages after two admins remove
themselves, and checks no "by" appears. `Services/MemberChangesTests.cs:181` searches in both orders, in Greek without
accents, and checks that one word each from two people finds nobody.

**Try it:** as Eleni, open **Members** → **Member changes** and type `alexiou giorgos`: Giorgos Alexiou's changes, the
surname first.
