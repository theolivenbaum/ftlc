// Writes what the driver embeds: the runtime and the C++ library as tokens (see Prepared).
Directory.CreateDirectory(args[0]);
Ftlc.Front.Prepared.Write(args[0]);
