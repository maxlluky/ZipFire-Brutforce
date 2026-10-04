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
1. ZipFire 1.5 targets **.NET 8** and is now **cross platform** (Windows, Linux, macOS). The
   .NET 8 SDK/runtime is required to build/run it.
2. Build and run:
````
# build (Release is strongly recommended - it enables full optimisation)
dotnet build ZipFire.sln -c Release

# run: <archive.zip> <passwords.txt> [output-folder]
dotnet ZipFire/bin/Release/net8.0/ZipFire.dll "test.zip" "passList.txt"

# or, on Windows, run the produced ZipFire.exe directly
.\ZipFire.exe "test.zip" "passList.txt"
````
3. The process starts automatically. Instead of printing every attempt (which was a major
   bottleneck), it now shows a live throughput counter and, once the password is found, exits,
   prints it and extracts the archive. Example:
````
ZipFire Version 1.5 by Marschall. Copyright 2026

Encryption : ZipCrypto (classic)
Test entry : secret.txt (336 bytes compressed)
Cores      : 8

Tested 200,001 passwords in 82 ms.

PASSWORD FOUND: hunter2
Extracted to: ZipFire_out
````

Info: first argument is the path to the .zip, second is the password list. An optional third
argument sets the extraction folder (default `./ZipFire_out`).

## What changed in 1.5 (performance)
Version 1.0.x re-opened the archive from disk, fully extracted a file to disk, and printed to the
console **on every single password** - on one CPU core. 1.5 was rewritten around how real password
recovery tools work:

* **Archive loaded into memory once** - no per-attempt disk I/O or re-parsing.
* **No extraction while searching** - a password is verified in RAM; the archive is only extracted
  once, after the correct password is found.
* **All CPU cores** - the search is parallelised across every available core.
* **Native ZipCrypto fast-path** - for classic (ZipCrypto) archives, a wrong password is rejected
  after decrypting just the 12-byte encryption header and comparing one verification byte, which
  eliminates ~255/256 of candidates almost for free. Survivors are fully decrypted, inflated and
  CRC-checked, so a reported hit is mathematically certain.
* **AES archives (WinZip AES-128/192/256)** are also supported via SharpZipLib. AES is intentionally
  slow by design (its PBKDF2 key derivation is deliberately expensive), so expect far lower rates
  there - that is true of every tool, GPU ones included.
* **Progress instead of per-attempt printing** - console I/O no longer dominates the runtime.

## Performance results
Measured on a 4-core cloud VM, ZipCrypto archive, 200k-entry wordlist:

| Version | Throughput (ZipCrypto)            |
| ------- | --------------------------------- |
| 1.0.4   | 100 000 / 24 min (~4 200 / min)   |
| 1.0.5   | ~ 500 000 - 1 000 000 / min       |
| 1.5.0   | **~ 2 400 000 / second** (~145 M / min on 4 cores) |

Throughput scales with core count. Numbers depend on hardware, archive contents and wordlist.

## What about the GPU?
A GPU can help, but honestly: the right GPU answer is not to re-implement a cracker here, it is to
use [hashcat](https://hashcat.net/) - extract the hash with `zip2john archive.zip` and run hashcat
mode `17200`/`17210`/`13600`. Writing and maintaining correct OpenCL/CUDA kernels for ZipCrypto and
WinZip-AES would be a very large effort for a result hashcat already provides far better. ZipFire's
goal is a small, fast, dependency-light **CPU** tool - and for ZipCrypto the CPU fast-path above is
already extremely fast because almost every candidate is rejected in ~12 byte operations, which is
memory-bandwidth rather than compute bound. If GPU support is ever added it would make most sense
for the AES PBKDF2 path, where the compute actually dominates.

## Copyright
The contents and works in this software created by the software operators are subject to German copyright law. The reproduction, editing, distribution and any kind of use outside the limits of copyright law require the written consent of the respective author or creator. Downloads and copies of this software are only permitted for private, non-commercial use.

Insofar as the content on this software was not created by the operator, the copyrights of third parties are observed. In particular, third-party content is identified as such. Should you nevertheless become aware of a copyright infringement, please inform us accordingly. If we become aware of any infringements, we will remove such contents immediately.

Source: [eRecht24.de](https://www.e-recht24.de/)
