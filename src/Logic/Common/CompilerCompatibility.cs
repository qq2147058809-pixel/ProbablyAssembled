// The netstandard2.1 target needs this marker for record/init compilation.
// Keep it with the pure code so that Logic compiles without game adapters.
namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }
