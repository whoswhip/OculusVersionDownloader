# Oculus Version Downloader

[![Codeberg](https://img.shields.io/badge/repo-origin-blue?style=flat&logo=codeberg&logoColor=white)](https://codeberg.org/whip/OculusVersionDownloader)
[![GitHub](https://img.shields.io/badge/repo-mirror-black?style=flat&logo=github&logoColor=white)](https://github.com/whoswhip/OculusVersionDownloader)

Oculus Version Downloader is a simple CLI tool for downloading specific versions of Oculus games. It will download the APK and associated OBB if it exists.

Dont expect the cleanest, best code, I haven't touched c# in some time...

## Usage

I wont be providing releases, im lazy, and you should be able to do it anyways

Get your token at https://developers.meta.com/vr/manage/settings/general<br>
I recommend you put your token in `.env` an example is shown at [.env.example](.env.example)

You can find the ID of the version you want to download from https://oculusdb.rui2015.me/

Anyways, to use it you can just run<br>
```bash
dotnet run -c Release -t "YOUR_META_DEV_TOKEN__DO_NOT_USE_THIS_IF_YOU_ARE_USING_ENV" -i THE_ID_OF_THE_VERSION_YOU_WANT_TO_DOWNLOAD
```

If you want OVD to hash the downloads then just append `--hash` to the command
