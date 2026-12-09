namespace Zatyshok.Domain.Common;

/// <summary>
/// The credentials of a request are not accepted: a wrong password, an ended session, a blocked account (FR-01,
/// UC-02). The API answers 401 with the message.
/// </summary>
public class UnauthenticatedException(string message) : Exception(message);
