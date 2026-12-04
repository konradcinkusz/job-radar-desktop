namespace Kariera.Contracts;

/// <summary>Marks a type that carries the user's personal content. Such types are never logged and never sent anywhere without pseudonymisation.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Property | AttributeTargets.Field)]
public sealed class SensitiveContentAttribute : Attribute;
