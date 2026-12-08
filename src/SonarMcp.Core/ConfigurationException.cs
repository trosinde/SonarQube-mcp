namespace SonarMcp.Core;

/// <summary>A configuration file under the data root is missing parts or cannot be parsed.</summary>
public sealed class ConfigurationException(string message, Exception? inner = null) : Exception(message, inner);
