using Parks.Members;
using Rowles.NativeABI.Attributes;

[assembly: NativeLibrary("mem")]
[assembly: NativeProjectAssembly(typeof(Garden), Async = true)]
[assembly: NativeContract("mem_garden_op_addition", Owns = true)]
[assembly: NativeContract("mem_garden_from_int32", Owns = true)]
[assembly: NativeContract("mem_garden_get_next", Owns = false)]
[assembly: NativeContract("mem_garden_try_next", Owns = false)]
[assembly: NativeContract("mem_garden_replant", Owns = false)]
