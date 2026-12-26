using System.ComponentModel.DataAnnotations;

namespace ResultSheetGenerator.Models;

public record TemplateSummary(string Id, string Name, string Subject, bool IsLab = false, bool HasLab = false);

public record ResultSummary(string Id, string Title, string Subject, int Students);

/// <summary>Data for the "Result sheets" page.</summary>
public class SheetsViewModel
{
    public List<TemplateSummary> Templates { get; init; } = new();
    public List<ResultSummary> Results { get; init; } = new();
}

/// <summary>The template and result editors are filled in by JavaScript; the page only needs the id.</summary>
public record EditorViewModel(string? Id, bool Lab = false);

public class LoginViewModel
{
    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "That does not look like an email address.")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Enter your password.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    public bool RememberMe { get; set; } = true;
    public string? ReturnUrl { get; set; }
}

public class RegisterViewModel
{
    [Required(ErrorMessage = "Enter your full name.")]
    [StringLength(150, ErrorMessage = "Your name can be at most 150 characters.")]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "That does not look like an email address.")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Choose a password.")]
    [StringLength(100, MinimumLength = 8, ErrorMessage = "The password must be at least 8 characters.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "Type the password again.")]
    [DataType(DataType.Password)]
    [Compare(nameof(Password), ErrorMessage = "The two passwords do not match.")]
    public string ConfirmPassword { get; set; } = "";

    public string? ReturnUrl { get; set; }
}

public class ErrorViewModel
{
    public int Status { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string? TraceId { get; set; }
}
