namespace Tessa.Studies;

// A problem with a study definition or its folder that the user has to fix.
public sealed class StudyException(string message, Exception? inner = null) : Exception(message, inner);
