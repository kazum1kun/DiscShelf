// Default tests are offline and operate exclusively on temporary files in ./work.
if (args.Length == 1 && args[0] == "--live-test")
    await Live.Run();
else if (args.Length == 1 && args[0] == "--explore-live")
    await Tests.ExploreLive();
else if (args.Length == 1 && args[0] == "--explore-links")
    await Tests.ExploreLive(true);
else if (args.Length == 1 && args[0] == "--explore-install-live")
    await Tests.ExploreInstallLive();
else if (args.Length == 1 && args[0] == "--explore-trisquel-live")
    await Tests.ExploreInstallLive(true);
else if (args.Length == 1 && args[0] == "--memtest-live")
    await Tests.MemTestLive();
else if (args.Length == 1 && args[0] == "--windows-live")
    await Tests.WindowsLive();
else if (args.Length == 1 && args[0] == "--windows-direct-live")
    await Tests.WindowsDirectLive();
else
    await Tests.Run();
