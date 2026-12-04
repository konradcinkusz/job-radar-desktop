namespace Kariera.Storage;

/// <summary>A stored document failed authentication (modified, moved to another record id, or encrypted under another key).</summary>
public sealed class StorageTamperedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The data key file is missing while encrypted data exists, so the data can never be read.</summary>
public sealed class StorageKeyMissingException(string message) : Exception(message);

/// <summary>The export passphrase is wrong (or the export file was modified).</summary>
public sealed class WrongPassphraseException() : Exception("The passphrase is wrong or the export file is damaged.");
