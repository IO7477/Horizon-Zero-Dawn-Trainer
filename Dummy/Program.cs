using System.Runtime.InteropServices;
unsafe {
    // 64 MB of noise, two decoys and the real value; a pointer cell for the path test.
    const int N = 16 * 1024 * 1024;
    int* p = (int*)NativeMemory.AllocZeroed(N, 4);
    var r = new Random(1); for (int i = 0; i < N; i++) p[i] = r.Next(5000);
    p[N - 1] = 987654; p[1234567] = 987654; p[0] = 987654;
    long* cell = (long*)NativeMemory.AllocZeroed(1, 8); *cell = (long)&p[1234560];
    Console.WriteLine($"{(long)&p[1234567]} {(long)cell}"); Console.Out.Flush();
    string? line; while ((line = Console.ReadLine()) != null) { p[1234567] = int.Parse(line); Console.WriteLine("ok"); Console.Out.Flush(); }
}
