using System.ComponentModel.DataAnnotations;

namespace SecretariArt.ViewModels;

public class RegisterViewModel
{
    // [Required] is explicit everywhere: the implicit "non-nullable means required" rule is skipped
    // when a field is missing from the posted form.
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterFirstName)), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "First name")]
    public string FirstName { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterLastName)), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "Last name")]
    public string LastName { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterEmail)), EmailAddress(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidEmail)), StringLength(256, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo))]
    public string Email { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterPhone)), Display(Name = "Phone number")]
    [RegularExpression(Messages.PhonePattern, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidPhone))]
    public string PhoneNumber { get; set; } = "";

    // Every rule at once, in one sentence (B15).
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChoosePassword)), DataType(DataType.Password), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), PasswordRules]
    public string Password { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.TypePasswordAgain)), DataType(DataType.Password), Display(Name = "Confirm password")]
    [Compare(nameof(Password), ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PasswordsDontMatch))]
    public string ConfirmPassword { get; set; } = "";
}

public class LoginViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterEmail)), EmailAddress(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidEmail))]
    public string Email { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterPassword)), DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Display(Name = "Keep me signed in")]
    public bool RememberMe { get; set; }
}

public class ForgotPasswordViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterEmail)), EmailAddress(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidEmail))]
    public string Email { get; set; } = "";
}

public class ResetPasswordViewModel
{
    // The link's email and code travel as hidden fields: missing only when the link was cut short.
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.LinkIncomplete))]
    public string Email { get; set; } = "";

    // The token from the emailed link, Base64Url-encoded so it survives the query string.
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.LinkIncomplete))]
    public string Code { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseNewPassword)), DataType(DataType.Password), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), PasswordRules]
    [Display(Name = "New password")]
    public string Password { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.TypeNewPasswordAgain)), DataType(DataType.Password), Display(Name = "Confirm new password")]
    [Compare(nameof(Password), ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PasswordsDontMatch))]
    public string ConfirmPassword { get; set; } = "";
}

// "My account" (Components/Pages/Account/MyAccount.razor) has two forms: the details and the password.
public class ProfileViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterFirstName)), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "First name")]
    public string FirstName { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterLastName)), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), Display(Name = "Last name")]
    public string LastName { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterPhone)), Display(Name = "Phone number")]
    [RegularExpression(Messages.PhonePattern, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidPhone))]
    public string PhoneNumber { get; set; } = "";
}

public class ChangePasswordViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterCurrentPassword)), DataType(DataType.Password), Display(Name = "Current password")]
    public string CurrentPassword { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.ChooseNewPassword)), DataType(DataType.Password), StringLength(100, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UpTo)), PasswordRules]
    [Display(Name = "New password")]
    public string NewPassword { get; set; } = "";

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.TypeNewPasswordAgain)), DataType(DataType.Password), Display(Name = "Confirm new password")]
    [Compare(nameof(NewPassword), ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.PasswordsDontMatch))]
    public string ConfirmPassword { get; set; } = "";
}

// My account's third form (email notifications step 5): the kinds of email the person wants, by their names
// (NotificationKind), one per ticked box. Text, not the enum: a crafted value then reaches the service, which refuses
// it under the boxes, instead of being dropped by form binding (which would read as "nothing ticked" and turn every
// optional email off). Nothing ticked posts nothing: the setter keeps an empty list.
public class EmailSettingsViewModel
{
    public List<string> Receive { get; set => field = value ?? []; } = [];
}

// The turn-off page (Components/Pages/Account/TurnOffEmails.razor): the signed token from the email's link, posted
// back with the button. Nothing else: the token alone says whose emails and which kind.
public class TurnOffEmailsViewModel
{
    public string? Token { get; set; }
}

// The confirm page's form (email notifications step 9): the link's account, code and where to go after signing in
// travel as hidden fields, with no messages (a missing or changed one is a link that doesn't work, which the page
// says). The account's password proves the person pressing the button is the one who chose it (review, step 9).
public class ConfirmEmailViewModel
{
    public string? UserId { get; set; }
    public string? Code { get; set; }
    public string? ReturnUrl { get; set; }

    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterAccountPassword)), DataType(DataType.Password)]
    public string Password { get; set; } = "";
}

// "Send the link again" (step 9).
public class ResendConfirmationViewModel
{
    [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.EnterEmail)), EmailAddress(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.InvalidEmail))]
    public string Email { get; set; } = "";
}
