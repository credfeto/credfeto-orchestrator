using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// save_project_cache's file as ProjectCache.DecodeOptions and Content give it. The files were recorded with bash 5.3
// and jq 1.8.2 running the pre-slice _wf_assoc_to_json body and jq -n write over the same options in the same order
// (the same in C.UTF-8 and en_US.UTF-8). Stdin, arguments and files are in the tests' printf %b text.
public sealed class ProjectCacheSaveTests : TestBase
{
    private const string BEFORE_OPTIONS =
        @"{\n  ""repo"": ""o/r"",\n  ""project_id"": ""P"",\n  ""status_field_id"": ""F"",\n  ""option_ids"": ";

    private const string AFTER_OPTIONS = @",\n  ""cache_version"": ""2"",\n  ""cached_at"": 1700000000\n}\n";

    private const string REPOSITORY = "o/r";
    private const string PROJECT_ID = "P";
    private const string STATUS_FIELD_ID = "F";
    private const string CACHE_VERSION = "2";
    private const string CACHED_AT = "1700000000";

    [Theory]
    [InlineData(@"", @"{}")]
    [InlineData(@"a\t1\n", @"{\n    ""a"": ""1""\n  }")]
    [InlineData(@"b\t2\na\t1\n", @"{\n    ""b"": ""2"",\n    ""a"": ""1""\n  }")]
    [InlineData(@"Planning\t\n", @"{\n    ""Planning"": """"\n  }")]
    [InlineData(@"q""\\\t\\x""\n", @"{\n    ""q\\""\\\\"": ""\\\\x\\""""\n  }")]
    [InlineData(@"\x01\x1f\x7f\t\x1b[0m\r\n", @"{\n    ""\\u0001\\u001f\\u007f"": ""\\u001b[0m\\r""\n  }")]
    [InlineData(
        @"ctl\t\x01\x02\x03\x04\x05\x06\x07\x08\x0b\x0c\r\x0e\x0f\x10\x11\x12\x13\x14\x15\x16\x17\x18\"
            + @"x19\x1a\x1b\x1c\x1d\x1e\x1f\x7f\n",
        @"{\n    ""ctl"": ""\\u0001\\u0002\\u0003\\u0004\\u0005\\u0006\\u0007\\b\\u000b\\f\\r\\u000e\\u00"
            + @"0f\\u0010\\u0011\\u0012\\u0013\\u0014\\u0015\\u0016\\u0017\\u0018\\u0019\\u001a\\u001b\\u001"
            + @"c\\u001d\\u001e\\u001f\\u007f""\n  }"
    )]
    [InlineData(
        @"\xe2\x80\xa8\t\xe2\x80\xa9\n\xef\xbb\xbfx\t\xf0\x9f\x98\x80\xef\xbb\xbf\n\xc2\x85\t\xc2\x9f\" + @"xc2\xa0\n",
        @"{\n    ""\xe2\x80\xa8"": ""\xe2\x80\xa9"",\n    ""\xef\xbb\xbfx"": ""\xf0\x9f\x98\x80\xef\xbb\xbf"""
            + @",\n    ""\xc2\x85"": ""\xc2\x9f\xc2\xa0""\n  }"
    )]
    [InlineData(
        @"a\xff\t\xc0\x80\n\xed\xa0\x80\t\xf0\x9f\n\xf4\x90\x80\x80\t\xe2\x82x\n",
        @"{\n    ""a\xef\xbf\xbd"": ""\xef\xbf\xbd\xef\xbf\xbd"",\n    ""\xef\xbf\xbd"": ""\xef\xbf\xbdx""\n  " + @"}"
    )]
    [InlineData(
        @"a\xff\t1\nb\t2\na\xfe\t3\na\xef\xbf\xbd\t4\n",
        @"{\n    ""a\xef\xbf\xbd"": ""4"",\n    ""b"": ""2""\n  }"
    )]
    [InlineData(
        @"x\\n\t\\t\n\\u0000\t\\ud800\n",
        @"{\n    ""x\\\\n"": ""\\\\t"",\n    ""\\\\u0000"": ""\\\\ud800""\n  }"
    )]
    [InlineData(@"\na\\tb\no1\n", @"{\n    ""a\\tb"": ""o1""\n  }")]
    [InlineData(@"\na\no\\n1\n", @"{\n    ""a"": ""o\\n1""\n  }")]
    [InlineData(@"\n\\\\\\n\n\\t\\\\t\n", @"{\n    ""\\\\\\n"": ""\\t\\\\t""\n  }")]
    [InlineData(@"\nx\\n\n\\n\\n\n", @"{\n    ""x\\n"": ""\\n\\n""\n  }")]
    [InlineData(
        @"\n\xff\\t\n\xe2\x82\n\xfe\n\\t\n",
        @"{\n    ""\xef\xbf\xbd\\t"": ""\xef\xbf\xbd"",\n    ""\xef\xbf\xbd"": ""\\t""\n  }"
    )]
    [InlineData(@"\n\\t\n\n", @"{\n    ""\\t"": """"\n  }")]
    [InlineData(
        @"long\t\xe2\x98\x95\\""x\xe2\x98\x95\\""x\xe2\x98\x95\\""x\xe2\x98\x95\\""x\xe2\x98\x95\\""x\xe2\x"
            + @"98\x95\\""x\xe2\x98\x95\\""x\xe2\x98\x95\\""x\xe2\x98\x95\\""x\xe2\x98\x95\\""x\xe2\x98\x95\\""x\x"
            + @"e2\x98\x95\\""x\n",
        @"{\n    ""long"": ""\xe2\x98\x95\\\\\\""x\xe2\x98\x95\\\\\\""x\xe2\x98\x95\\\\\\""x\xe2\x98\x9"
            + @"5\\\\\\""x\xe2\x98\x95\\\\\\""x\xe2\x98\x95\\\\\\""x\xe2\x98\x95\\\\\\""x\xe2\x98\x95\\\\\\""x\xe"
            + @"2\x98\x95\\\\\\""x\xe2\x98\x95\\\\\\""x\xe2\x98\x95\\\\\\""x\xe2\x98\x95\\\\\\""x""\n  }"
    )]
    public static void TheFileIsWhatJqWroteForTheOptions(string stdin, string optionIds)
    {
        byte[] content = ProjectCache.Content(
            repository: REPOSITORY,
            projectId: PROJECT_ID,
            statusFieldId: STATUS_FIELD_ID,
            options: ProjectCache.DecodeOptions(PrintfEscapes.Decode(stdin)),
            cacheVersion: CACHE_VERSION,
            cachedAt: CACHED_AT
        );

        Assert.Equal(expected: BEFORE_OPTIONS + optionIds + AFTER_OPTIONS, actual: PrintfEscapes.Encode(content));
    }

    [Theory]
    [InlineData(
        @"",
        @"",
        @"",
        @"",
        @"1700000000",
        @"{\n  ""repo"": """",\n  ""project_id"": """",\n  ""status_field_id"": """",\n  ""option_ids"": {\n    ""a"":"
            + @" ""1""\n  },\n  ""cache_version"": """",\n  ""cached_at"": 1700000000\n}\n"
    )]
    [InlineData(
        @"o/r\n",
        @"P""\\\t\n\x01\x7f",
        @"\xe2\x80\xa8\xe2\x80\xa9\xef\xbb\xbf",
        @"\xf0\x9f\x98\x80\xc2\x85",
        @"1700000000",
        @"{\n  ""repo"": ""o/r\\n"",\n  ""project_id"": ""P\\""\\\\\\t\\n\\u0001\\u007f"",\n  ""status_field_id"""
            + @": ""\xe2\x80\xa8\xe2\x80\xa9\xef\xbb\xbf"",\n  ""option_ids"": {\n    ""a"": ""1""\n  },\n  ""cache_v"
            + @"ersion"": ""\xf0\x9f\x98\x80\xc2\x85"",\n  ""cached_at"": 1700000000\n}\n"
    )]
    [InlineData(
        @"\x1b[31m",
        @"P\\u0041",
        @"\r\n",
        @"2",
        @"0",
        @"{\n  ""repo"": ""\\u001b[31m"",\n  ""project_id"": ""P\\\\u0041"",\n  ""status_field_id"": ""\\r\\n"",\n"
            + @"  ""option_ids"": {\n    ""a"": ""1""\n  },\n  ""cache_version"": ""2"",\n  ""cached_at"": 0\n}\n"
    )]
    [InlineData(
        @"o/r",
        @"P",
        @"F",
        @"2",
        @"999999999999999",
        @"{\n  ""repo"": ""o/r"",\n  ""project_id"": ""P"",\n  ""status_field_id"": ""F"",\n  ""option_ids"": {\n   "
            + @" ""a"": ""1""\n  },\n  ""cache_version"": ""2"",\n  ""cached_at"": 999999999999999\n}\n"
    )]
    [InlineData(
        @"o/r",
        @"P",
        @"F",
        @"2",
        @"-9223372036854775808",
        @"{\n  ""repo"": ""o/r"",\n  ""project_id"": ""P"",\n  ""status_field_id"": ""F"",\n  ""option_ids"": {\n   "
            + @" ""a"": ""1""\n  },\n  ""cache_version"": ""2"",\n  ""cached_at"": -9223372036854775808\n}\n"
    )]
    [InlineData(
        @"o/r",
        @"P",
        @"F",
        @"2",
        @"-1",
        @"{\n  ""repo"": ""o/r"",\n  ""project_id"": ""P"",\n  ""status_field_id"": ""F"",\n  ""option_ids"": {\n   "
            + @" ""a"": ""1""\n  },\n  ""cache_version"": ""2"",\n  ""cached_at"": -1\n}\n"
    )]
    public static void TheFileIsWhatJqWroteForTheArguments(
        string repository,
        string projectId,
        string statusFieldId,
        string cacheVersion,
        string cachedAt,
        string file
    )
    {
        byte[] content = ProjectCache.Content(
            repository: Argument(repository),
            projectId: Argument(projectId),
            statusFieldId: Argument(statusFieldId),
            options: ProjectCache.DecodeOptions("a\t1\n"u8),
            cacheVersion: Argument(cacheVersion),
            cachedAt: cachedAt
        );

        Assert.Equal(expected: file, actual: PrintfEscapes.Encode(content));
    }

    // Each option as "<name> -> <id>" in printf %b text, the options joined by " | "
    [Theory]
    [InlineData(@"", @"")]
    [InlineData(@"\n", @"")]
    [InlineData(@"a\t1\nb\t\n", @"a -> 1 | b -> ")]
    [InlineData(@"a\\n\t\\t\\\\\n", @"a\\n -> \\t\\\\")]
    [InlineData(@"\xff\t\xf0\x9f\n\xfe\t\xe2\x82x\n", @"\xef\xbf\xbd -> \xef\xbf\xbd | \xef\xbf\xbd -> \xef\xbf\xbdx")]
    [InlineData(@"\na\\tb\n\\n\n\\\\t\n\\\\\\\\n\n", @"a\tb -> \n | \\t -> \\\\n")]
    [InlineData(@"\nx\xff\n\\t\xf0\x9f\n", @"x\xef\xbf\xbd -> \t\xef\xbf\xbd")]
    [InlineData(@"\n\\t\n\n", @"\t -> ")]
    [InlineData(@"\xef\xbb\xbfa\t\r\n", @"\xef\xbb\xbfa -> \r")]
    public static void TheOptionsAreReadInBothFormats(string stdin, string options)
    {
        IReadOnlyList<KeyValuePair<string, string>> decoded = ProjectCache.DecodeOptions(PrintfEscapes.Decode(stdin));

        Assert.Equal(
            expected: options,
            actual: string.Join(
                separator: " | ",
                values: decoded.Select(option => Encoded(option.Key) + " -> " + Encoded(option.Value))
            )
        );
    }

    [Theory]
    [InlineData(@"a\t1")]
    [InlineData(@"a\t1\n\n")]
    [InlineData(@"a1\n")]
    [InlineData(@"\t1\n")]
    [InlineData(@"a\t1\t2\n")]
    [InlineData(@"a\t1\na\t2\n")]
    [InlineData(@"a\xff\t1\na\xff\t2\n")]
    [InlineData(@"a\x00\t1\n")]
    [InlineData(@"\na\n")]
    [InlineData(@"\na\n1")]
    [InlineData(@"\n\n1\n")]
    [InlineData(@"\na\n1\na\n2\n")]
    [InlineData(@"\na\\x\n1\n")]
    [InlineData(@"\na\\r\n1\n")]
    [InlineData(@"\na\\\n1\n")]
    [InlineData(@"\na\tb\n1\n")]
    [InlineData(@"\na\n1\x00\n")]
    public static void StdinBashCannotSendIsRefused(string stdin)
    {
        byte[] input = PrintfEscapes.Decode(stdin);

        Assert.Throws<StateRefusedException>(() => ProjectCache.DecodeOptions(input));
    }

    [Theory]
    [InlineData("01000")]
    [InlineData("1e3")]
    [InlineData("")]
    [InlineData("-0")]
    [InlineData("-01")]
    [InlineData("-")]
    [InlineData(" 1")]
    [InlineData("10000000000000000000")]
    public static void ACachedAtThatIsNotAPlainNumberIsRefused(string cachedAt)
    {
        Assert.Throws<StateRefusedException>(() =>
            ProjectCache.Content(
                repository: REPOSITORY,
                projectId: PROJECT_ID,
                statusFieldId: STATUS_FIELD_ID,
                options: [],
                cacheVersion: CACHE_VERSION,
                cachedAt: cachedAt
            )
        );
    }

    [Fact]
    public static void ARepeatedNameKeepsItsFirstPlaceAndTakesTheLastId()
    {
        byte[] content = ProjectCache.Content(
            repository: REPOSITORY,
            projectId: PROJECT_ID,
            statusFieldId: STATUS_FIELD_ID,
            options: [new(key: "x", value: "1"), new(key: "y", value: "2"), new(key: "x", value: "3")],
            cacheVersion: CACHE_VERSION,
            cachedAt: CACHED_AT
        );

        Assert.Equal(
            expected: BEFORE_OPTIONS + @"{\n    ""x"": ""3"",\n    ""y"": ""2""\n  }" + AFTER_OPTIONS,
            actual: PrintfEscapes.Encode(content)
        );
    }

    private static string Argument(string text)
    {
        return Encoding.UTF8.GetString(PrintfEscapes.Decode(text));
    }

    private static string Encoded(string text)
    {
        return PrintfEscapes.Encode(Encoding.UTF8.GetBytes(text));
    }
}
