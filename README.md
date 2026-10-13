<a href="https://calysoft.net">
    <img src=ZipFire/spider.ico? alt="ZipFire" title="ZipFire" align="right" height="60" />
</a>

# ZipFire-Brutforce
.zip-File Brutforcer written in C#
This project is for demonstration purposes and should not be used for illegal purposes!

* This project and its function are under the german copyright.
* Reproduction, editing, distribution and any kind of exploitation outside the limits of copyright
require the written consent of the respective author or creator.
* Downloads and copies of this software are for private, non-commercial use only.

## How to use ZipFire
1. ZipFire is written in the .NET Framework v4.8 (required)
2. Start the programm with following args with cmd or PowerShell. Arg: .zip-Path passlist.txt. Example:
````
.\ZipFire.exe "test.zip" "passList.txt"
````
Optional 3rd arg `--cpu` forces the CPU-only path even if a GPU is available (useful for debugging or on machines without a compatible GPU driver):
````
.\ZipFire.exe "test.zip" "passList.txt" --cpu
````
3. The Brutforce process starts automatically. As soon as the correct password is found, the program exits and displays the required time and the password. This can look like this:
````
ZipFire Version 1.6 by Marschall. Copyright 2020

Using Cuda accelerator: NVIDIA GeForce RTX 3060
Checked 2000000 passwords on GPU (0 verified so far)...
Candidate passed quick-check, verifying: minecraftTreeView5

Process finished. Thank you for using ZipFire :) The correct password was: "minecraftTreeView5"
The process took 196 milliseconds
````

Info: Put in the first arg the path to the .zip and use the second arg for the password-list.
Since version 1.6, ZipFire no longer prints every single attempted password (that console I/O was
itself the bottleneck once millions of passwords/second became possible) - it only prints
candidates that pass the quick check and periodic progress.

## GPU offload (since version 1.6)
Version 1.6 adds GPU-accelerated password screening, built on [ILGPU](https://ilgpu.net/), for
archives using the classic "ZipCrypto" password encryption (the default for plain password-protected
.zip files, e.g. from Windows Explorer or 7-Zip without the "AES-256" option):

* Every encrypted ZIP entry starts with a 12-byte encryption header. ZipFire derives the ZipCrypto
  cipher keys for a candidate password, decrypts just those 12 bytes, and compares the last byte
  against an expected checksum byte - a check that rejects a wrong password ~255 times out of 256,
  without ever touching the (potentially large) compressed payload.
* That check is cheap and embarrassingly parallel, so it runs as a GPU kernel across millions of
  candidates per batch. ILGPU JIT-compiles the same kernel to **CUDA** on NVIDIA GPUs or **OpenCL**
  on AMD/Intel GPUs, whichever driver is present - no code changes needed per vendor.
* Every candidate that passes the quick check is then verified for real (full decrypt + integrity
  check via SharpZipLib) before ZipFire reports it as the answer, so a false positive from the fast
  check can never produce a wrong result - only a wasted verification of one candidate.
* If no compatible GPU/driver is found, or `--cpu` is passed, ZipFire automatically falls back to
  ILGPU's CPU accelerator (same code path, just vectorized on the CPU) so the program keeps working
  on any machine.
* **AES-encrypted** archives (WinZip/7-Zip "AES-256") use a different scheme (PBKDF2 + AES + HMAC)
  that this quick check does not apply to. For those, ZipFire falls back to a multi-threaded CPU
  verification pass across all available cores - still faster than the original single-threaded
  loop, just without the GPU quick-check speedup. Full GPU acceleration for AES archives is a
  possible future version.

**Why not Vulkan?** Vulkan's compute shaders aren't a practical fit for this in .NET - there is no
mainstream .NET compute library targeting Vulkan the way ILGPU targets CUDA/OpenCL, and hand-rolling
SPIR-V shaders and the full pipeline/descriptor-set setup would add a lot of risk for no benefit over
OpenCL, which already covers the same AMD/Intel GPUs. CUDA + OpenCL together cover effectively all
discrete and integrated GPUs.

**Build note:** ILGPU is referenced via NuGet `PackageReference`. Run a NuGet restore (Visual
Studio does this automatically on build) before compiling.

## How we want to improve the program
The next generations/versions of the program will be strongly modified for cross platform use. We also attach great importance to extreme performance at small application size. We know that performance cannot be achieved like commercial applications. Nevertheless we give our best and try to get everything out.
Looking ahead, a future version may extend GPU acceleration to AES-encrypted archives as well.

## Performance results
| Version | Password / Minutes |
| ------- | ------------------ |
| >1.0.4  | -                  |
| 1.0.4   | 100 000 / 24       |
| 1.0.5   | ~ 500 000 -> 1 000 000 |
| 1.6 (GPU, ZipCrypto) | Millions per minute - throughput is now limited by the wordlist's disk read speed and GPU model rather than the cipher check itself. |

## Copyright
The contents and works in this software created by the software operators are subject to German copyright law. The reproduction, editing, distribution and any kind of use outside the limits of copyright law require the written consent of the respective author or creator. Downloads and copies of this software are only permitted for private, non-commercial use.

Insofar as the content on this software was not created by the operator, the copyrights of third parties are observed. In particular, third-party content is identified as such. Should you nevertheless become aware of a copyright infringement, please inform us accordingly. If we become aware of any infringements, we will remove such contents immediately.

Source: [eRecht24.de](https://www.e-recht24.de/)
