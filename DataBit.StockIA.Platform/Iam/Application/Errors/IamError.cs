namespace DataBit.StockIA.Platform.Iam.Application.Errors;

/// <summary>Errors of the Identity &amp; Access Management bounded context (their names are the problem titles).</summary>
public enum IamError
{
    InvalidCredentials,
    AccountLocked,

    /// <summary>The plan of the restaurant allows fewer users than it has, and this account is not among the ones kept.</summary>
    AccountSuspended,

    InvalidResetCode,
    EmailAlreadyTaken,
    UserNotFound,
    CurrentPasswordInvalid,
    SamePassword,
    LastAdministrator,
    CannotRemoveYourself,
    DatabaseError
}
