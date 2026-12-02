#if !NET11_0_OR_GREATER
namespace System.Runtime.CompilerServices;

/// <summary>
/// What the C# 15 compiler marks a <c>closed</c> class with, which .NET 11 ships and older runtimes do not. This copy
/// lets the <c>net8.0</c> and <c>net10.0</c> builds compile a <c>closed</c> class; the restriction it stands for lives
/// in the compiler, so it needs nothing from the runtime. Internal, and only in an assembly that declares a
/// <c>closed</c> class: an assembly this one grants <c>InternalsVisibleTo</c> must not declare a copy of its own
/// (CS0436).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class IsClosedTypeAttribute : Attribute;
#endif
