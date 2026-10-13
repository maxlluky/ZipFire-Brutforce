using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ILGPU;
using ILGPU.Runtime;

namespace ZipFire
{
    /// <summary>
    /// GPU-accelerated batch runner for the ZipCrypto "quick header check"
    /// (see <see cref="ZipCrypto"/>). Built on top of ILGPU, which JIT-compiles
    /// the kernel below to CUDA PTX on NVIDIA GPUs or to OpenCL on AMD/Intel
    /// GPUs - whichever driver is actually present on the machine - and falls
    /// back to a vectorized CPU accelerator if no GPU/driver is available, so
    /// the program keeps working either way.
    ///
    /// Note on Vulkan: Vulkan's compute shaders are not a practical fit for
    /// this kind of workload in .NET - there is no mainstream .NET compute
    /// library targeting Vulkan the way ILGPU targets CUDA/OpenCL, and using it
    /// directly would mean hand-writing SPIR-V shader modules and the full
    /// pipeline/descriptor-set plumbing via something like Silk.NET for very
    /// little benefit over OpenCL, which already covers the same AMD/Intel
    /// GPUs. CUDA (NVIDIA) + OpenCL (everyone else) therefore cover the same
    /// hardware with far less risk.
    /// </summary>
    public sealed class GpuCracker : IDisposable
    {
        public const int MaxPasswordLength = 64;
        private const int DefaultBatchSize = 2_000_000;

        private readonly Context _context;
        private readonly Accelerator _accelerator;
        private readonly Action<Index1D, ArrayView<byte>, ArrayView<int>, int, ArrayView<uint>, ArrayView<byte>, byte, ArrayView<byte>> _kernel;

        public string AcceleratorName => _accelerator.Name;
        public AcceleratorType AcceleratorType => _accelerator.AcceleratorType;
        public static int RecommendedBatchSize => DefaultBatchSize;

        private GpuCracker(Context context, Accelerator accelerator)
        {
            _context = context;
            _accelerator = accelerator;
            _kernel = accelerator.LoadAutoGroupedStreamKernel<
                Index1D, ArrayView<byte>, ArrayView<int>, int, ArrayView<uint>, ArrayView<byte>, byte, ArrayView<byte>>(
                QuickCheckKernel);
        }

        /// <summary>
        /// Tries to create an accelerated cracker. Prefers a real GPU (CUDA,
        /// then OpenCL) unless <paramref name="forceCpu"/> is set; if no GPU or
        /// driver is found it still returns an ILGPU CPU accelerator so the
        /// exact same batching/verification code path keeps working. Returns
        /// null only if ILGPU could not be initialized at all, in which case
        /// the caller should use the plain CPU fallback in Program.cs instead.
        /// </summary>
        public static GpuCracker TryCreate(bool forceCpu, out string statusMessage)
        {
            Context context = null;
            try
            {
                context = Context.Create(builder => builder.Default());

                Device device = SelectDevice(context, forceCpu);
                if (device == null)
                {
                    context.Dispose();
                    statusMessage = "No ILGPU compatible device found.";
                    return null;
                }

                Accelerator accelerator = device.CreateAccelerator(context);
                statusMessage = string.Format("Using {0} accelerator: {1}", accelerator.AcceleratorType, accelerator.Name);
                return new GpuCracker(context, accelerator);
            }
            catch (Exception ex)
            {
                context?.Dispose();
                statusMessage = "GPU initialization failed (" + ex.Message + "), falling back to CPU.";
                return null;
            }
        }

        private static Device SelectDevice(Context context, bool forceCpu)
        {
            List<Device> devices = context.Devices.ToList();
            if (devices.Count == 0)
            {
                return null;
            }

            if (!forceCpu)
            {
                Device cuda = devices.FirstOrDefault(d => d.AcceleratorType == AcceleratorType.Cuda);
                if (cuda != null)
                {
                    return cuda;
                }

                Device openCl = devices.FirstOrDefault(d => d.AcceleratorType == AcceleratorType.OpenCL);
                if (openCl != null)
                {
                    return openCl;
                }
            }

            return devices.FirstOrDefault(d => d.AcceleratorType == AcceleratorType.CPU) ?? devices.First();
        }

        /// <summary>
        /// Runs the quick header check for an entire batch of password
        /// candidates in parallel and returns the indexes of the ones that
        /// passed - i.e. the ones worth a real verification attempt.
        /// </summary>
        public List<int> ScanBatch(IReadOnlyList<string> passwords, uint[] crcTable, byte[] encryptionHeader, byte checkByte)
        {
            int count = passwords.Count;
            byte[] flatPasswords = new byte[count * MaxPasswordLength];
            int[] lengths = new int[count];

            for (int i = 0; i < count; i++)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(passwords[i]);
                int len = Math.Min(bytes.Length, MaxPasswordLength);
                Array.Copy(bytes, 0, flatPasswords, i * MaxPasswordLength, len);
                lengths[i] = len;
            }

            using (MemoryBuffer1D<byte, Stride1D.Dense> passwordBuffer = _accelerator.Allocate1D(flatPasswords))
            using (MemoryBuffer1D<int, Stride1D.Dense> lengthBuffer = _accelerator.Allocate1D(lengths))
            using (MemoryBuffer1D<uint, Stride1D.Dense> crcBuffer = _accelerator.Allocate1D(crcTable))
            using (MemoryBuffer1D<byte, Stride1D.Dense> headerBuffer = _accelerator.Allocate1D(encryptionHeader))
            using (MemoryBuffer1D<byte, Stride1D.Dense> resultBuffer = _accelerator.Allocate1D<byte>(count))
            {
                _kernel(count, passwordBuffer.View, lengthBuffer.View, MaxPasswordLength, crcBuffer.View, headerBuffer.View, checkByte, resultBuffer.View);
                _accelerator.Synchronize();

                byte[] results = resultBuffer.GetAsArray1D();

                List<int> hits = new List<int>();
                for (int i = 0; i < count; i++)
                {
                    if (results[i] == 1)
                    {
                        hits.Add(i);
                    }
                }
                return hits;
            }
        }

        public void Dispose()
        {
            _accelerator?.Dispose();
            _context?.Dispose();
        }

        /// <summary>
        /// The actual GPU kernel: one thread per password candidate. Mirrors
        /// <see cref="ZipCrypto"/> byte for byte, but inlined (no cross-method
        /// calls) to keep it straightforward for ILGPU to JIT to both
        /// CUDA and OpenCL.
        /// </summary>
        public static void QuickCheckKernel(
            Index1D index,
            ArrayView<byte> passwordBuffer,
            ArrayView<int> passwordLengths,
            int maxPasswordLength,
            ArrayView<uint> crcTable,
            ArrayView<byte> encryptionHeader,
            byte checkByte,
            ArrayView<byte> results)
        {
            int length = passwordLengths[index];
            int offset = index * maxPasswordLength;

            uint key0 = 0x12345678u;
            uint key1 = 0x23456789u;
            uint key2 = 0x34567890u;

            for (int i = 0; i < length; i++)
            {
                byte c = passwordBuffer[offset + i];
                key0 = crcTable[(int)((key0 ^ c) & 0xFF)] ^ (key0 >> 8);
                key1 = (key1 + (key0 & 0xFF)) * 134775813u + 1u;
                key2 = crcTable[(int)((key2 ^ (byte)(key1 >> 24)) & 0xFF)] ^ (key2 >> 8);
            }

            byte lastDecrypted = 0;
            for (int i = 0; i < ZipCrypto.HeaderLength; i++)
            {
                uint temp = key2 | 2u;
                byte keystream = (byte)((temp * (temp ^ 1u)) >> 8);
                byte decrypted = (byte)(encryptionHeader[i] ^ keystream);

                key0 = crcTable[(int)((key0 ^ decrypted) & 0xFF)] ^ (key0 >> 8);
                key1 = (key1 + (key0 & 0xFF)) * 134775813u + 1u;
                key2 = crcTable[(int)((key2 ^ (byte)(key1 >> 24)) & 0xFF)] ^ (key2 >> 8);

                lastDecrypted = decrypted;
            }

            results[index] = (byte)(lastDecrypted == checkByte ? 1 : 0);
        }
    }
}
