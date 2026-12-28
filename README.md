# QMAC
The only MAC-Spoofer you need.

## Features

- Lists your physical network adapters (Ethernet and Wi-Fi)
- Shows the current and factory MAC address
- Generates a random, valid MAC address, or lets you enter your own
- Restores the factory address with one click
- Checks afterwards whether the driver actually accepted the new address

## Usage

1. Double click `build.bat` (if you didn't download the `QMAC.exe`)
2. Run `QMAC.exe` and accept the administrator prompt.
3. Select your adapter.
4. Click **Random** (or type an address) and then **Apply**. Your connection drops for a few seconds.
5. Click **Restore original** to go back to the factory address.

The new address survives reboots until you restore it.

## Build

Run `build.cmd`. It uses the C# compiler included with Windows (`csc.exe` from .NET Framework 4.x), so you do not need Visual Studio or an SDK.

## How it works

QMAC writes the `NetworkAddress` value to the adapter's driver key under `HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}` and then restarts the adapter. Restoring removes that value.

## Troubleshooting

- **Wi-Fi address does not change:** turn off *Random hardware addresses* under Settings > Network & internet > Wi-Fi. The second character of the address must be `2`, `6`, `A` or `E`.
- **Still unchanged:** some drivers ignore the setting.

## Disclaimer

Only use this on devices and networks you own or have permission to use.

## License

[MIT](LICENSE)
