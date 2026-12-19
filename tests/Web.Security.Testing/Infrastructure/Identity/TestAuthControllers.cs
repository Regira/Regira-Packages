using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Web.Controllers;
using Regira.Security.Authentication.Web.Models;

namespace Web.Security.Testing.Infrastructure.Identity;

// Concrete controllers over the abstract Security.Authentication.Web base controllers.
// Routes (auth, auth/password, users) and actions are inherited from the bases.

public class TestAccountController(
    ITokenHelper tokenHelper,
    UserManager<TestUser> userManager,
    IUserClaimsPrincipalFactory<TestUser> claimsFactory,
    ILogger<TestAccountController> logger)
    : AccountControllerBase<TestUser>(tokenHelper, userManager, claimsFactory, logger);

public class TestPasswordController(UserManager<TestUser> userManager)
    : PasswordControllerBase<TestUser>(userManager);

public class TestUsersController(UserManager<TestUser> userManager)
    : UserControllerBase<TestUser>(userManager);

// Open sign-up, as the guide's self-registration recipe opens it: an override marked [AllowAnonymous].
public class TestSignUpUsersController(UserManager<TestUser> userManager)
    : UserControllerBase<TestUser>(userManager)
{
    [AllowAnonymous]
    public override Task<IActionResult> Create(UserInput model, [FromServices] IEmailSender mailer) => base.Create(model, mailer);
}

// Accounts created by administrators only.
public class TestAdminOnlyUsersController(UserManager<TestUser> userManager)
    : UserControllerBase<TestUser>(userManager)
{
    protected override Task<bool> CanCreateUser() => Task.FromResult(User.IsInRole("Administrator"));
}

// A client that tells its user when to try again.
public class TestRevealingAccountController(
    ITokenHelper tokenHelper,
    UserManager<TestUser> userManager,
    IUserClaimsPrincipalFactory<TestUser> claimsFactory)
    : AccountControllerBase<TestUser>(tokenHelper, userManager, claimsFactory)
{
    protected override bool RevealsLockout => true;
}

// The three bases take any user keyed by a string, not only IdentityUser. Abstract, so MVC never maps it; it only has
// to compile.
public class StringKeyUser : IdentityUser<string>;

public abstract class StringKeyPasswordController(UserManager<StringKeyUser> userManager)
    : PasswordControllerBase<StringKeyUser>(userManager);

// A second credential in a subclass applies the sign-in options through the base's check, as the guide's recipe does.
// Abstract, so MVC never maps it; it only has to compile.
public abstract class SecondCredentialAccountController(
    ITokenHelper tokenHelper,
    UserManager<TestUser> userManager,
    IUserClaimsPrincipalFactory<TestUser> claimsFactory)
    : AccountControllerBase<TestUser>(tokenHelper, userManager, claimsFactory)
{
    protected Task<bool> MaySignIn(TestUser user) => CanSignIn(user);
}
