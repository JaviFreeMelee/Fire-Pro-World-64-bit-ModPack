FixSteam.cs is the complete source of FixSteam.exe. It opens
Assembly-CSharp-firstpass.dll with the dnlib library (MIT, see ../dnlib-LICENSE.txt)
and changes the six Steam callback methods so they work in a 64-bit game.
It does not use the network and writes only the DLL you give it plus a .bak copy.
dnlib source: https://github.com/0xd4d/dnlib
