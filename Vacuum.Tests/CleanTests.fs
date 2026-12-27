// SPDX-FileCopyrightText: 2024-2026 Vacuum contributors <https://github.com/ForNeVeR/Vacuum>
//
// SPDX-License-Identifier: MIT

module Vacuum.Tests.CleanTests

open System

open Xunit

open Vacuum
open Vacuum.Clean
open Vacuum.FileSystem
open Vacuum.Tests.Framework
open Vacuum.Tests.Framework.FileSystemUtils

[<Fact>]
let ``Cleaner removes an outdated file``(): unit =
    use directory = prepareEnvironment [| Temp.CreateFile("file.txt") |]
    let result = clean <| CleanParameters.Normal(directory.Path, Temp.DefaultDateTime.AddDays(1.0))
    Assert.Equal(1, result.States[Recycled])
    Assert.True(result.OldestRemaining.IsNone)
    Assert.Equal(Array.empty, directory.GetFiles())

[<Fact>]
let ``Period cleanup reports the oldest entry even if nothing was removed``(): unit =
    let cutoff = DateTime(2011, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    use directory = prepareEnvironment [|
        Temp.CreateFile("newer.txt", cutoff.AddDays(1.0))
        Temp.CreateFile("oldest.txt", cutoff)
    |]
    let result = clean <| CleanParameters.Normal(directory.Path, cutoff)
    Assert.Equal(2, result.ItemsAfter)
    Assert.Equal(Some (directory.Path / "oldest.txt", cutoff), result.OldestRemaining)

[<Fact>]
let ``A recent child keeps an old directory and determines its reported date``(): unit =
    let cutoff = DateTime(2011, 1, 1, 0, 0, 0, DateTimeKind.Utc)
    let childDate = cutoff.AddDays(1.0)
    use directory = prepareEnvironment [|
        Temp.CreateFile("remove.txt")
        Temp.CreateFile("folder/recent.txt", childDate)
        Temp.CreateDirectory("folder")
        Temp.CreateFile("newer.txt", cutoff.AddDays(2.0))
    |]
    let result = clean <| CleanParameters.Normal(directory.Path, cutoff)
    Assert.Equal(2, result.ItemsAfter)
    Assert.Equal(Some (directory.Path / "folder", childDate), result.OldestRemaining)

[<Fact>]
let ``Cleaner doesn't remove anything in WhatIf mode``(): unit =
    use directory = prepareEnvironment [| Temp.CreateFile("file.txt") |]
    let result = clean <| CleanParameters.WhatIf(directory.Path, Temp.DefaultDateTime.AddDays(1.0))
    Assert.True(result.OldestRemaining.IsNone)
    Assert.False(result.States.ContainsKey Recycled)
    Assert.Equal(1, result.States[WillBeRemoved])
    Assert.Equal([| "file.txt" |], directory.GetFiles())

[<Fact>]
let ``Cleaner should always clean the bytes it told to`` () =
    let M = 1024L * 1024L
    use directory = prepareEnvironment [|
        Temp.CreateFile("file0.txt", size = 10L * M)
        Temp.CreateFile("file1.txt", size = 10L * M)
        Temp.CreateFile("file2.txt", size = 10L * M)
    |]
    let result = clean <| CleanParameters.Normal(directory.Path, bytesToFree = 15L * M)
    Assert.True(result.OldestRemaining.IsNone)
    Assert.Equal<string> ([| "file2.txt" |], directory.GetFiles())

[<Fact>]
let ``Cleaner should not fail on long paths``(): unit =
    let fileName = String ('x', 251) + ".txt"
    use directory = prepareEnvironment [| Temp.CreateFile(fileName, DateTime(2010, 1, 1)) |]
    let stats = clean <| CleanParameters.Normal(directory.Path, DateTime(2011, 1, 1))
    Assert.Equal([| fileName |], directory.GetFiles())
    Assert.Equal(directory.Path / fileName, fst stats.OldestRemaining.Value)
    Assert.Equal(1, stats.States[Error])

[<Fact>]
let ``Cleaner should delete long paths when forced``(): unit =
    let fileName = String ('x', 251) + ".txt"
    use directory = prepareEnvironment [| Temp.CreateFile(fileName, DateTime(2010, 1, 1)) |]
    let stats = clean <| CleanParameters.ForceDelete(directory.Path, DateTime(2011, 1, 1))
    Assert.Equal(1, stats.States[ForceDeleted])
    Assert.Equal(Array.empty, directory.GetFiles())

[<Fact>]
let ``Cleaner should delete a file name ending with dot when forced``(): unit =
    use directory = prepareEnvironment [| Temp.CreateFile("foo.", DateTime(2010, 1, 1)) |]
    let stats = clean <| CleanParameters.ForceDelete(directory.Path, DateTime(2011, 1, 1))
    Assert.Equal(1, stats.States[ForceDeleted])
    Assert.Equal(Array.empty, directory.GetFiles())

[<Fact>]
let ``Cleaner is unable to delete a file from a directory ending with a dot without force mode``(): unit =
    use directory = prepareEnvironment [|
        Temp.CreateFile("ddd./test.txt")
        Temp.CreateDirectory "ddd."
    |]
    let stats = clean <| CleanParameters.Normal(directory.Path, Temp.DefaultDateTime.AddDays(1.0))
    Assert.Equal(1, stats.States[Error])

[<Fact>]
let ``Cleaner deletes a file in a directory ending with a dot when forced``(): unit =
    use directory = prepareEnvironment [|
        Temp.CreateFile("ddd./test.txt")
        Temp.CreateDirectory "ddd."
    |]
    let stats = clean <| CleanParameters.ForceDelete(directory.Path, Temp.DefaultDateTime.AddDays(1.0))
    Assert.Equal(1, stats.States[ForceDeleted])

[<Fact>]
let ``Cleaner should be able to force-delete the directory trees with paths consisting of spaces``(): unit =
    use directory = prepareEnvironment [
        Temp.CreateFile(" / / /name.txt")
        Temp.CreateDirectory(" / / /")
        Temp.CreateDirectory(" / /")
        Temp.CreateDirectory(" /")
    ]
    let result = clean <| CleanParameters.ForceDelete(directory.Path, DateTime(2011, 1, 1))
    Assert.Empty(Array.ofSeq <| directory.GetFiles())
    Assert.Equal(1, result.States[ForceDeleted])

[<Fact>]
let ``Cleaner should not fail on invalid junctions``(): unit =
    use testDataRoot = prepareEnvironment [|
        Temp.CreateDirectory("directory")
        Temp.CreateJunction("junction", "directory")
    |]

    let directory = testDataRoot.Path / "directory"
    FileSystem.Directory.deleteRecursive directory

    let result = clean <| CleanParameters.Normal(testDataRoot.Path, DateTime(2011, 1, 1))
    Assert.Equal(0, result.States[ScanError])

[<Fact>]
let ``Cleaner should not visit junctions' internals``(): unit =
    use testDataRoot = prepareEnvironment [|
        Temp.CreateDirectory("directory", DateTime(2011, 1, 1))
        Temp.CreateFile("directory/file.txt", DateTime(2010, 1, 1))
        Temp.CreateJunction("junction", "directory")
    |]

    clean <| CleanParameters.Normal(testDataRoot.Path, DateTime(2011, 1, 1)) |> ignore

    Assert.NotEmpty(Directory.enumerateFileSystemEntries(testDataRoot.Path / "directory"))

[<Fact>]
let ``Cleaner should recycle junctions``(): unit =
    use testDataRoot = prepareEnvironment [|
        Temp.CreateFile("directory/file.txt", DateTime(2011, 1, 1))
        Temp.CreateJunction("junction", "directory", DateTime(2010, 1, 1))
    |]

    clean <| CleanParameters.Normal(testDataRoot.Path, DateTime(2011, 1, 1)) |> ignore

    Assert.NotEmpty(Directory.enumerateFileSystemEntries(testDataRoot.Path / "directory"))
    Assert.False(File.exists(testDataRoot.Path / "junction"))

[<Fact>]
let ``Cleaner should clean empty directories``(): unit =
    use testDataRoot = prepareEnvironment [|
        Temp.CreateDirectory("myDir", DateTime(2010, 1, 1))
    |]
    let stats = clean <| CleanParameters.Normal(testDataRoot.Path, DateTime(2011, 1, 1))
    Assert.Equal(1, stats.States[Recycled])

[<Fact>]
let ``Cleaner should properly calculate occupied space``(): unit =
    use testDataRoot = prepareEnvironment [|
        Temp.CreateFile("directory1/subDir1/subDir2/file.txt", size = 1)
        Temp.CreateFile("directory2/subDir1/subDir2/file.txt", size = 1)
    |]

    let stats = clean <| CleanParameters.Normal(testDataRoot.Path, bytesToFree = 2)

    Assert.Empty(Directory.enumerateFileSystemEntries testDataRoot.Path)
    Assert.Equal(2, stats.States[Recycled])
