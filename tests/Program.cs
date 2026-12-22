// Default tests are offline and operate exclusively on temporary files in ./work.
if (args.Length == 1 && args[0] == "--live-test")
    await Live.Run();
else
    await Tests.Run();
