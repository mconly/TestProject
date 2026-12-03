namespace TestProject.Services;

/// <summary>Thrown when a caller supplies a malformed or disallowed path or item name.</summary>
public sealed class InvalidPathException(string message) : Exception(message);

/// <summary>Thrown when a path attempts to escape the configured root directory or violates security rules.</summary>
public sealed class PathAccessDeniedException(string message) : Exception(message);

/// <summary>Thrown when a requested file or directory does not exist.</summary>
public sealed class PathNotFoundException(string message) : Exception(message);

/// <summary>Thrown when a create, upload, copy, or move target already exists and overwrite is disabled.</summary>
public sealed class PathAlreadyExistsException(string message) : Exception(message);

/// <summary>Thrown when an uploaded payload exceeds configured size limits.</summary>
public sealed class PayloadTooLargeException(string message) : Exception(message);
