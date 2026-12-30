using Parks.Values;
using Rowles.NativeABI.Attributes;

[assembly: NativeLibrary("val")]
[assembly: NativeProjectAssembly(typeof(Echo))]
[assembly: NativeContract("val_echo_wait", Meaning = "microseconds")]
