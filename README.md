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
3. The Brutforce process starts automatically. All tried passwords are displayed in the console. As soon as the correct password is found, the program exits and displays the required time. The last password is the correct password. This can look like this:
````
ZipFire Version 1.4 by Marschall. Copyright 2020

Try to encrypt with: hello
Try to encrypt with: testpasswd
Try to encrypt with: user123
Try to encrypt with: minecraftTreeView5
Try to encrypt with: 1234qwer!

Process finished. Thank you for using ZipFire :) The process took 196 milliseconds
````

Info: Put in the first arg the path to the .zip and use the second arg for the password-list.
This project is only for demonstration purposes and is not performed to be efficient.

## How we want to improve the program
The next generations/versions of the program will be strongly modified for cross platform use. We also attach great importance to extreme performance at small application size. We know that performance cannot be achieved like commercial applications. Nevertheless we give our best and try to get everything out. 
Version announcement. The following version 1.5 will receive a performance boost through CPU Profiler enhanced programming, making the tool more suitable for use.

## Performance results
| Version | Password / Minutes |
| ------- | ------------------ |
| >1.0.4  | -                  |
| 1.0.4   | 100 000 / 24       |
| 1.0.5   | ~ 500 000 -> 1 000 000 |

## Copyright
The contents and works in this software created by the software operators are subject to German copyright law. The reproduction, editing, distribution and any kind of use outside the limits of copyright law require the written consent of the respective author or creator. Downloads and copies of this software are only permitted for private, non-commercial use.

Insofar as the content on this software was not created by the operator, the copyrights of third parties are observed. In particular, third-party content is identified as such. Should you nevertheless become aware of a copyright infringement, please inform us accordingly. If we become aware of any infringements, we will remove such contents immediately.

Source: [eRecht24.de](https://www.e-recht24.de/)
