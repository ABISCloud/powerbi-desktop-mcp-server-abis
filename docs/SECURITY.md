# Security

## Report a vulnerability

Please do not open a public issue for a security problem. Write to [dave@abis-cloud.nl](mailto:dave@abis-cloud.nl) with:

- what you found and how to reproduce it
- the version (the number in the file name of the executable)
- what an attacker could do with it

You will get an answer within five working days. We will tell you when a fix is released and credit you in the change log if you wish.

## Supported versions

Fixes go into the latest release only.

## What the server can reach

The server runs with the rights of the user who starts it. It connects to the Analysis Services instance of Power BI Desktop on the same machine and refuses any other server address. Known limits are listed under "Security and privacy" in the [README](../README.md#security-and-privacy): the local HTTP endpoint has no login, tools accept file paths without restricting them to a folder, and log files contain model data.
