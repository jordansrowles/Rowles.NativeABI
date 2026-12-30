using Parks.Errors;
using Rowles.NativeABI.Attributes;

[assembly: NativeLibrary("err")]
// The base type comes first here. The more exact rule must still win.
[assembly: NativeStatusMap(typeof(ParkException), 100, "park")]
[assembly: NativeStatusMap(typeof(ShutException), 101, "shut")]
[assembly: NativeProject(typeof(Failures), "err")]
