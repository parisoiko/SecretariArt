namespace SecretariArt.Services;

// The outcome of a user action that can fail for a reason worth showing (e.g. "That invite code doesn't exist.").
// A success can carry a message too, when the service knows details the controller doesn't (e.g. whose request it was),
// and the id of what it created, so the controller can go straight to it.
// A refusal that belongs to one field of the form names it (Field: the property of the service's input, such as
// nameof(ClassroomInput.Name)), so the page can show it under that field rather than at the top (milestone 8). A
// refusal about the whole form (a clash in the timetable) names none.
// A form of many rows (Prices) can be refused for several fields at once: Problems holds each field's message, and
// Error all of them, one per line, for anything that shows the refusal as text.
public record ServiceResult(bool Succeeded, string? Error = null, string? Message = null, int? CreatedId = null, string? Field = null,
    IReadOnlyList<FieldProblem>? Problems = null)
{
    public static ServiceResult Ok(string? message = null, int? createdId = null) => new(true, Message: message, CreatedId: createdId);

    public static ServiceResult Fail(string error, string? field = null) => new(false, error, Field: field);

    // Several fields' refusals; error is the whole refusal as text (each problem named, one per line).
    public static ServiceResult Fail(IReadOnlyList<FieldProblem> problems, string error) => new(false, error, Problems: problems);
}

// One field's refusal on a form of many rows: Field names the row's field ("Courses[12].Price", by the row's id), and
// Message says what's wrong in words that sit under that field.
public record FieldProblem(string Field, string Message);
