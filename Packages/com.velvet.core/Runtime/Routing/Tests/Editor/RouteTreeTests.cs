using System;
using NUnit.Framework;
using Velvet;
using Velvet.TestUtilities;
using static Velvet.Tests.RouteTestStubs;

namespace Velvet.Tests
{
    [TestFixture]
    internal sealed class RouteTreeTests
    {
        #region Basic matching

        // GREEN_ON_BASE(refactor): the rows are cases these methods already ran, with the same literals.
        [TestCase("/", "about", "/about", "about", TestName = "Given_FlatRoutes_When_MatchingExactPath_Then_ReturnsThatRoute")]
        [TestCase("users/:id", "users/new", "/users/new", "users/new", TestName = "Given_DynamicDeclaredBeforeStatic_When_PathMatchesStatic_Then_StaticWins")]
        [TestCase("users/:id", "users/new", "/users/42", "users/:id", TestName = "Given_DynamicAndStaticSiblings_When_PathOnlyMatchesDynamic_Then_DynamicWins")]
        public void Given_TwoSiblingRoutes_When_Matched_Then_TheMoreSpecificMatchWins(string first, string second, string url, string expected)
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route(first),
                Route(second),
            });

            // Act
            var result = tree.Match(url);

            // Assert
            Assert.That(result[0].Route.Path, Is.EqualTo(expected));
        }

        [Test]
        public void Given_FlatRoutes_When_MatchingExactPath_Then_ChainHasSingleEntry()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("/"),
                Route("about"),
            });

            // Act
            var result = tree.Match("/about");

            // Assert
            Assert.That(result.Count, Is.EqualTo(1));
        }

        [Test]
        public void Given_RootRoute_When_MatchingRootPath_Then_ResolvesToRootRoute()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("/") });

            // Act
            var result = tree.Match("/");

            // Assert
            Assert.That(result[0].Route.Path, Is.EqualTo("/"));
        }

        [Test]
        public void Given_NonMatchingPath_When_Matching_Then_ReturnsNull()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("about") });

            // Act
            var result = tree.Match("/nonexistent");

            // Assert
            Assert.That(result, Is.Null);
        }

        [Test]
        public void Given_AnyTree_When_MatchingNullPath_Then_ReturnsNull()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("about") });

            // Act
            var result = tree.Match(null);

            // Assert
            Assert.That(result, Is.Null);
        }

        [Test]
        public void Given_AnyTree_When_MatchingEmptyPath_Then_ReturnsNull()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("about") });

            // Act
            var result = tree.Match(string.Empty);

            // Assert
            Assert.That(result, Is.Null);
        }

        [Test]
        public void Given_RouteTreeMatch_When_ReturnAnnotationsRead_Then_TheChainIsNullableAndItsParamsAreNot()
        {
            // Arrange
            var match = typeof(RouteTree).GetMethod(nameof(RouteTree.Match))!;
            var matchParams = typeof(RouteMatch).GetProperty(nameof(RouteMatch.Params))!.GetMethod!;

            // Act
            var annotations = (
                chain: NullableAnnotationProbe.ReturnAnnotation(match),
                parameters: NullableAnnotationProbe.ReturnAnnotation(matchParams));

            // Assert
            Assert.That(
                annotations,
                Is.EqualTo((
                    NullableAnnotationProbe.Annotation.Nullable,
                    NullableAnnotationProbe.Annotation.NotNullable)),
                "Match declares the null it returns for a path no branch consumes, against a sibling "
                + "declared non-null. Match's constructed nullable return type is what makes the compiler "
                + "emit the annotation as a flag array, so this case also fixes which element of that "
                + "array the probe reads");
        }

        #endregion

        #region Parameters

        // GREEN_ON_BASE(refactor): the rows are cases these methods already ran, with the same literals.
        [TestCase("avatar/:id", "/avatar/123", "id", "123", TestName = "Given_ParameterRoute_When_MatchingConcretePath_Then_ExtractsParamValue")]
        [TestCase("users/:id", "/Users/5", "id", "5", TestName = "Given_DefaultParamRouteWithLiteralPrefix_When_PrefixCaseDiffers_Then_MatchesAndExtractsParam")]
        [TestCase("Files/*", "/files/a.png", "*", "a.png", TestName = "Given_DefaultSplatRoute_When_LiteralPrefixCaseDiffers_Then_MatchesAndCapturesTail")]
        [TestCase("files/*", "/files/a/b/c", "*", "a/b/c", TestName = "Given_SplatRoute_When_TailHasMultipleSegments_Then_CapturesWholeTail")]
        [TestCase("users/:id?", "/users/42", "id", "42", TestName = "Given_OptionalParamRoute_When_ValuePresent_Then_CapturesValue")]
        public void Given_ARouteWithAParam_When_Matched_Then_TheParamIsCaptured(string route, string url, string param, string expected)
        {
            // Arrange
            var tree = new RouteTree(new[] { Route(route) });

            // Act
            var result = tree.Match(url);

            // Assert
            Assert.That(result[0].Params[param], Is.EqualTo(expected));
        }

        [Test]
        public void Given_MultiParameterRoute_When_MatchingConcretePath_Then_ExtractsAllParams()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("user/:userId/post/:postId") });

            // Act
            var result = tree.Match("/user/abc/post/456");

            // Assert
            Assert.That((result[0].Params["userId"], result[0].Params["postId"]), Is.EqualTo(("abc", "456")));
        }

        #endregion

        #region Nested routes

        [Test]
        public void Given_NestedRoutes_When_MatchingLeafPath_Then_ReturnsFullParentFirstChain()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("/", children: new[]
                {
                    Route("room", children: new[]
                    {
                        Route("edit"),
                    }),
                }),
            });

            // Act
            var result = tree.Match("/room/edit");

            // Assert
            Assert.That(
                new[] { result[0].Route.Path, result[1].Route.Path, result[2].Route.Path },
                Is.EqualTo(new[] { "/", "room", "edit" }));
        }

        [Test]
        public void Given_NestedRouteWithParam_When_MatchingLeafPath_Then_ParamIsVisibleAtLeafLevel()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("/", children: new[]
                {
                    Route("avatar/:id"),
                }),
            });

            // Act
            var result = tree.Match("/avatar/xyz");

            // Assert
            Assert.That(result[1].Params["id"], Is.EqualTo("xyz"));
        }

        [Test]
        public void Given_NestedRouteWithParam_When_MatchingLeafPath_Then_EveryLevelSharesTheCumulativeParamSet()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("/", children: new[]
                {
                    Route("avatar/:id"),
                }),
            });

            // Act
            var result = tree.Match("/avatar/xyz");

            // Assert
            Assert.That(result[0].Params, Is.SameAs(result[1].Params));
        }

        #endregion

        #region Index routes

        [Test]
        public void Given_ParentWithIndexChild_When_MatchingParentPath_Then_IndexChildJoinsTheChain()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("room", children: new[]
                {
                    new RouteDefinition { Index = true, Element = V.Component(StubA) },
                    Route("edit"),
                }),
            });

            // Act
            var result = tree.Match("/room");

            // Assert
            Assert.That(
                new[] { result[0].Route.Path, result[1].Route.Index.ToString() },
                Is.EqualTo(new[] { "room", "True" }));
        }

        #endregion

        #region Case sensitivity

        // GREEN_ON_BASE(refactor): the rows are cases these methods already ran, with the same literals.
        [TestCase("About", "/about", TestName = "Given_DefaultLiteralRoute_When_QueriedWithDifferentCase_Then_Matches")]
        [TestCase("About", "/About", TestName = "Given_DefaultLiteralRoute_When_QueriedWithSameCase_Then_Matches")]
        [TestCase("Docs/intro?", "/DOCS/INTRO", TestName = "Given_DefaultOptionalLiteralRoute_When_QueriedWithDifferentCase_Then_Matches")]
        [TestCase("docs/intro?", "/docs/intro", TestName = "Given_OptionalLiteralRoute_When_SegmentPresent_Then_Matches")]
        [TestCase("docs/intro?", "/docs", TestName = "Given_OptionalLiteralRoute_When_SegmentAbsent_Then_Matches")]
        public void Given_ALiteralRoute_When_QueriedWithAPathItCovers_Then_Matches(string route, string url)
        {
            // Arrange
            var tree = new RouteTree(new[] { Route(route) });

            // Act
            var result = tree.Match(url);

            // Assert
            Assert.That(result, Is.Not.Null);
        }

        [Test]
        public void Given_RouteDefinitionInitDefault_When_QueriedWithDifferentCase_Then_Matches()
        {
            // Bypass the RouteTestStubs.Route() helper (which explicitly assigns CaseSensitive) and exercise
            // RouteDefinition's init default directly, pinning the production sentinel: reverting
            // CaseSensitive's init default to true on the type fails this test even if the helper keeps false.
            // Arrange
            var tree = new RouteTree(new[] { new RouteDefinition { Path = "About" } });

            // Act
            var result = tree.Match("/about");

            // Assert
            Assert.That(result, Is.Not.Null);
        }

        [Test]
        public void Given_CaseSensitiveRoute_When_QueriedWithDifferentCase_Then_DoesNotMatch()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("About", caseSensitive: true) });

            // Act
            var result = tree.Match("/about");

            // Assert
            Assert.That(result, Is.Null);
        }

        [Test]
        public void Given_CaseSensitiveRoute_When_QueriedWithSameCase_Then_Matches()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("About", caseSensitive: true) });

            // Act
            var result = tree.Match("/About");

            // Assert
            Assert.That(result, Is.Not.Null);
        }

        [Test]
        public void Given_CaseSensitiveParentWithDefaultChild_When_ChildLiteralCaseDiffers_Then_ChildStaysInsensitive()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("Files", caseSensitive: true, children: new[]
                {
                    Route("Photos"),
                }),
            });

            // Act
            var result = tree.Match("/Files/photos");

            // Assert
            Assert.That(result, Is.Not.Null);
        }

        [Test]
        public void Given_CaseSensitiveParentWithDefaultChild_When_ParentLiteralCaseDiffers_Then_ParentStaysSensitive()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("Files", caseSensitive: true, children: new[]
                {
                    Route("Photos"),
                }),
            });

            // Act
            var result = tree.Match("/files/photos");

            // Assert
            Assert.That(result, Is.Null);
        }

        [Test]
        public void Given_CaseSensitiveLiteralAndDynamicSibling_When_LiteralCaseRejects_Then_FallsThroughToDynamic()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("About", caseSensitive: true),
                Route(":slug"),
            });

            // Act
            var result = tree.Match("/ABOUT");

            // Assert
            Assert.That(result[0].Route.Path, Is.EqualTo(":slug"));
        }

        [Test]
        public void Given_CaseSensitiveLiteralAndDynamicSibling_When_FallsThroughToDynamic_Then_CapturesOriginalCaseValue()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("About", caseSensitive: true),
                Route(":slug"),
            });

            // Act
            var result = tree.Match("/ABOUT");
            Assume.That(result[0].Route.Path, Is.EqualTo(":slug"), "Precondition: the dynamic sibling won the match");

            // Assert
            Assert.That(result[0].Params["slug"], Is.EqualTo("ABOUT"));
        }

        #endregion

        #region Validation

        [Test]
        public void Given_NullRouteArray_When_Constructing_Then_ThrowsArgumentNullException()
        {
            // Act + Assert
            Assert.Throws<ArgumentNullException>(() => new RouteTree(null));
        }

        [Test]
        public void Given_MidRouteSplat_When_Constructing_Then_ThrowsArgumentException()
        {
            // Act + Assert
            Assert.Throws<ArgumentException>(() => new RouteTree(new[] { Route("files/*/download") }));
        }

        [Test]
        public void Given_ASplatRouteWithChildren_When_Constructing_Then_ThrowsArgumentException()
        {
            // Act + Assert — the same swallowing one route path away, where the refusal above did not
            // reach: the splat and the segment behind it arrive from different routes.
            Assert.Throws<ArgumentException>(() => new RouteTree(new[]
            {
                Route("files/*", children: new[] { Route("download") }),
            }));
        }

        // GREEN_ON_BASE(characterization): the control for the refusal above, and the shape it is
        // asking the author to write instead. Green on both sides is the whole point of it.
        [Test]
        public void Given_ASplatRouteWithNoChildren_When_Constructing_Then_ItIsAccepted()
        {
            // Act + Assert
            Assert.DoesNotThrow(() => new RouteTree(new[] { Route("files/*") }));
        }

        #endregion

        #region Splat

        [Test]
        public void Given_SplatRoute_When_TailIsEmpty_Then_CapturesEmptyString()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("files/*") });

            // Act
            var result = tree.Match("/files");

            // Assert
            Assert.That(result[0].Params["*"], Is.EqualTo(string.Empty));
        }

        [Test]
        public void Given_SplatAndStaticSibling_When_PathMatchesStatic_Then_StaticOutranksSplat()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("*"),
                Route("about"),
            });

            // Act
            var result = tree.Match("/about");

            // Assert
            Assert.That(result[0].Route.Path, Is.EqualTo("about"),
                "A static segment outranks a splat for the same path");
        }

        #endregion

        #region Optional

        [Test]
        public void Given_OptionalParamRoute_When_ValueAbsent_Then_KeyIsNotCaptured()
        {
            // Arrange
            var tree = new RouteTree(new[] { Route("users/:id?") });

            // Act
            var result = tree.Match("/users");

            // Assert
            Assert.That(result[0].Params.ContainsKey("id"), Is.False);
        }

        // GREEN_ON_BASE(characterization): the base dropped the capture its abandoned reading made, and here the branch without `:id` carries none.
        [Test]
        public void Given_AnOptionalParamTheSkipPathMatchesPast_When_Matched_Then_TheAbandonedCaptureIsGone()
        {
            // Arrange — the branch with `:id` takes "end" as `id` and then has nothing left for the
            // segment behind it; the branch without `:id` is what matches.
            var tree = new RouteTree(new[] { Route(":id?/end") });

            // Act
            var result = tree.Match("/end");

            // Assert — the match rides along, because a tree that matched nothing carries no capture
            // either.
            Assert.That((result != null, result != null && result[0].Params.ContainsKey("id")),
                        Is.EqualTo((true, false)));
        }

        // GREEN_ON_BASE(characterization): a route neither of its branches reaches matched nothing on the base as well.
        [Test]
        public void Given_AnOptionalParamWhosePresentAndSkipPathsBothFail_When_Matched_Then_NothingMatches()
        {
            // Arrange — the same route, at a URL neither branch reaches: taking `wrong` as `id` leaves
            // nothing for `end`, and the branch without `:id` puts `end` against `wrong`.
            var tree = new RouteTree(new[] { Route(":id?/end") });

            // Act
            var result = tree.Match("/wrong");

            // Assert
            Assert.That(result, Is.Null);
        }

        // GREEN_ON_BASE(characterization): the base kept the param through the literal's failed reading, as the branch without the literal keeps it here.
        [Test]
        public void Given_AnOptionalLiteralSharingAParamsName_When_ItsPresentPathFails_Then_TheParamSurvives()
        {
            // Arrange — the optional is a literal spelled `p`, and the param before it is named `p` too.
            // The branch with the literal fails against "a".
            var tree = new RouteTree(new[] { Route(":p/p?/a") });

            // Act
            var result = tree.Match("/a/a");

            // Assert — a capture keyed on the literal's text would take `p` with it.
            Assert.That((result != null, result != null ? result[0].Params["p"] : null),
                        Is.EqualTo((true, "a")));
        }

        // GREEN_ON_BASE(characterization): an empty capture is already left out of the base. Measured:
        // widening the emptiness test to admit it leaves the fixture green apart from this case.
        [Test]
        public void Given_AUrlWithAnEmptySegment_When_ItIsCaptured_Then_TheBaseDoesNotCarryIt()
        {
            // Arrange — the split that produces path segments does not drop empty entries, so `//`
            // arrives as a segment and a param captures it.
            var tree = new RouteTree(new[] { Route("docs/:slug/edit") });

            // Act
            var result = tree.Match("/docs//edit");

            // Assert — the capture rides along, because a URL that matched nothing would satisfy the
            // base half having captured nothing.
            Assert.That((result != null ? result[0].Params["slug"] : null,
                         result != null ? result[0].PathnameBase : null),
                        Is.EqualTo(("", "/docs/edit")));
        }

        // GREEN_ON_BASE(characterization): the segment an optional literal took is in the pathname base on the base tree as here.
        [Test]
        public void Given_AnOptionalLiteralTakingTheFirstSegment_When_Matched_Then_TheBaseCarriesIt()
        {
            // Arrange — the segment it takes is the URL's first.
            var tree = new RouteTree(new[] { Route("intro?") });

            // Act
            var result = tree.Match("/intro");

            // Assert
            Assert.That(result[0].PathnameBase, Is.EqualTo("/intro"));
        }

        [Test]
        public void Given_OptionalLiteralRoute_When_SegmentAbsent_Then_TheBaseIsThePathTheUrlHeld()
        {
            // Arrange — the base is what a relative navigation resolves against, so a segment the URL
            // never carried puts every hop from here onto an address that does not exist.
            var tree = new RouteTree(new[] { Route("docs/intro?") });

            // Act
            var result = tree.Match("/docs");

            // Assert
            Assert.That(result[0].PathnameBase, Is.EqualTo("/docs"));
        }

        // GREEN_ON_BASE(characterization): the present half of the pair below, so dropping every optional segment cannot pass as dropping an absent one.
        [Test]
        public void Given_OptionalLiteralRoute_When_SegmentPresent_Then_TheBaseCarriesIt()
        {
            // Arrange — the control: the same route with the segment matched, where it belongs.
            var tree = new RouteTree(new[] { Route("docs/intro?") });

            // Act
            var result = tree.Match("/docs/intro");

            // Assert
            Assert.That(result[0].PathnameBase, Is.EqualTo("/docs/intro"));
        }

        [Test]
        public void Given_AChildUnderAnAbsentOptionalLiteral_When_Matched_Then_TheParentBaseSkipsIt()
        {
            // Arrange — the harder half to notice: the child renders as expected while its parent's
            // base names a path one segment longer than the URL, so `..` lands somewhere that still
            // matches and the next hop compounds it.
            var tree = new RouteTree(new[]
            {
                Route("docs/intro?", children: new[] { Route("api") }),
            });

            // Act
            var result = tree.Match("/docs/api");

            // Assert
            Assert.That(result[0].PathnameBase, Is.EqualTo("/docs"));
        }

        #endregion

        #region Ranking by specificity

        [Test]
        public void Given_DynamicAndStaticSiblings_When_PathOnlyMatchesDynamic_Then_CapturesParam()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("users/:id"),
                Route("users/new"),
            });

            // Act
            var result = tree.Match("/users/42");
            Assume.That(result[0].Route.Path, Is.EqualTo("users/:id"), "Precondition: the dynamic route matched");

            // Assert
            Assert.That(result[0].Params["id"], Is.EqualTo("42"));
        }

        [Test]
        public void Given_NestedBranch_When_MatchingDeepPath_Then_DeeperLeafEndsTheChain()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("shop", children: new[]
                {
                    Route("cart"),
                }),
            });

            // Act
            var result = tree.Match("/shop/cart");

            // Assert
            Assert.That(result[result.Count - 1].Route.Path, Is.EqualTo("cart"));
        }

        #endregion

        #region RouteId

        [Test]
        public void Given_ParentWithIndexChild_When_Matching_Then_IndexRouteIdDoesNotCollideWithParent()
        {
            // Arrange
            var tree = new RouteTree(new[]
            {
                Route("room", children: new[]
                {
                    new RouteDefinition { Index = true, Element = V.Component(StubA) },
                }),
            });

            // Act
            var result = tree.Match("/room");

            // Assert
            Assert.That(
                (result[0].RouteId, result[1].RouteId),
                Is.EqualTo(("0", "0-0")),
                "The index route id is disambiguated from its parent's id");
        }

        #endregion
    }
}
