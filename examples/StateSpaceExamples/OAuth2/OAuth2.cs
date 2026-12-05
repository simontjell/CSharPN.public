using System;
using System.Text;
using System.Security.Cryptography;
using CSharPN.Core;

namespace StateSpaceExamples.OAuth;

// The OAuth2 authorisation code flow of the PNSE'26 paper (papers/PNSE26/paper/model2.cs),
// unchanged except that the places are exposed as fields so that state-space
// predicates can read their markings, and that LoggedIn is an InOut port of AuthSystemPage.

// ── Colour sets ─────────────────────────────────────────────

public record User(int Id, string Name)
{
    public string CsrfState  => $"s{Id}";
    public int    BrowseTime => Id * 5;      // Alice=5, Bob=10, Carol=15
    public override string ToString() => Name;
}

public record AuthCode(User User, string Code, string State)
{
    public bool ValidCsrf(User u) => State == u.CsrfState;
    public override string ToString() => string.IsNullOrEmpty(Code) ? $"Code({User})" : $"Code({User}): {Code}";

    public static AuthCode Create(User u, int seq) {
        var hash = System.Security.Cryptography.SHA256
            .HashData(System.Text.Encoding.UTF8.GetBytes($"{u.Id}:{seq}"));
        return new(u, Convert.ToHexString(hash)[..8], u.CsrfState);
    }
}

public record Session(User User, int TokenId)
{
    public override string ToString() => $"Ses({User})";
}

// ── Hierarchical timed OAuth2 ───────────────────────────────

public static class Config 
{
    public const int AuthTime     = 2;
    public const int ExchangeTime = 1;
    public const int SessionTTL   = 12;
}

public class UserPage : CpnPage
{
    public UserPage(
        Place<User> idle,
        Place<AuthCode> authReq,
        Place<AuthCode> authResp,
        Place<Timed<AuthCode>> exchg,
        Place<Session> loggedIn,
        Place<Timed<Session>> browsing)
        : base("User")
    {
        InOut(idle);
        Out(authReq);
        In(authResp);
        Out(exchg);
        InOut(loggedIn);
        In(browsing);

        var waiting = AddPlace<User>("Waiting");

        var u   = new Var<User>("u");
        var c   = new Var<AuthCode>("c");
        var se  = new Var<Session>("se");
        var se2 = new Var<Session>("se2");

        // Browser initiates login → request to auth server
        AddTransition("Login")
            .Input(idle, u)
            .Output(waiting, u)
            .Output(authReq,
                () => new AuthCode(u.Val, "", u.Val.CsrfState),
                "AuthReq")
            .Build();

        // Browser receives verified code, validates CSRF
        AddTransition("ReceiveCode")
            .Input(authResp, c)
            .Input(waiting, u)
            .Guard(() => c.Val.ValidCsrf(u.Val))
            .TimedOutput(exchg, () => c.Val, Config.ExchangeTime)
            .Build();

        // User done browsing → logout
        AddTransition("Logout")
            .TimedInput(browsing, se)
            .Input(loggedIn, se2)
            .Guard(() => se.Val.TokenId == se2.Val.TokenId)
            .Output(idle, () => se.Val.User)
            .Build();
    }
}

public class AuthSystemPage : CpnPage
{
    public AuthSystemPage(
        Place<User> idle,
        Place<AuthCode> authReq,
        Place<AuthCode> authResp,
        Place<Timed<AuthCode>> exchg,
        Place<Session> loggedIn,
        Place<Timed<Session>> browsing)
        : base("AuthSystem")
    {
        Out(idle);
        In(authReq);
        Out(authResp);
        In(exchg);
        InOut(loggedIn);   // Out in the paper; SessionExpire also takes the session back, and
                           // port types are enforced since then.
        Out(browsing);

        var authSlot   = AddPlace("AuthSlot", Multiset.Of(1));
        var authing    = AddTimedPlace<AuthCode>("Authing");
        var nextCodeId = AddPlace("NextCodeId", Multiset.Of(1));
        var nextTokId  = AddPlace("NextTokId", Multiset.Of(1));
        var expiry     = AddTimedPlace<Session>("Expiry");

        // Variable names differ from those of UserPage: names must be unique per model
        // (checked since the PNSE'26 version).
        var c    = new Var<AuthCode>("code");
        var s    = new Var<int>("slot");
        var cid  = new Var<int>("cid");
        var tid  = new Var<int>("tid");
        var se   = new Var<Session>("exp");
        var se2  = new Var<Session>("ses");

        // Auth server receives request (acquires slot)
        AddTransition("Authenticate")
            .Input(authReq, c).Input(authSlot, s)
            .TimedOutput(authing, () => c.Val, Config.AuthTime)
            .Build();

        // Auth server generates a new code and sends response, releases slot
        AddTransition("IssueCode")
            .TimedInput(authing, c)
            .Input(nextCodeId, cid)
            .Output(nextCodeId, () => cid.Val + 1)
            .Output(authResp,
                () => AuthCode.Create(c.Val.User, cid.Val))
            .Output(authSlot, () => 1, "1")
            .Build();

        // Token granted → session + expiry + browse timer
        AddTransition("GrantToken")
            .TimedInput(exchg, c).Input(nextTokId, tid)
            .Output(nextTokId, () => tid.Val + 1)
            .Output(loggedIn, () => new Session(c.Val.User, tid.Val))
            .TimedOutput(expiry,
                () => new Session(c.Val.User, tid.Val), Config.SessionTTL)
            .TimedOutput(browsing,
                () => new Session(c.Val.User, tid.Val),
                () => c.Val.User.BrowseTime)
            .Build();

        // Session expires before user logs out
        AddTransition("SessionExpire")
            .TimedInput(expiry, se).Input(loggedIn, se2)
            .Guard(() => se.Val.TokenId == se2.Val.TokenId)
            .Output(idle, () => se.Val.User)
            .Build();
    }
}

// ── Assembly ────────────────────────────────────────────────

public class OAuth2 : HierarchicalCpnModel
{
    public readonly Place<User>            Idle;
    public readonly Place<AuthCode>        AuthReq, AuthResp;
    public readonly Place<Timed<AuthCode>> Exchanging;
    public readonly Place<Session>         LoggedIn;
    public readonly Place<Timed<Session>>  Browsing;

    public OAuth2() : base("OAuth2")
    {
        Idle       = AddPlace("Idle", Multiset.Of(
            new User(1, "Alice"),
            new User(2, "Bob"),
            new User(3, "Carol")));
        AuthReq    = AddPlace<AuthCode>("AuthReq");
        AuthResp   = AddPlace<AuthCode>("AuthResp");
        Exchanging = AddTimedPlace<AuthCode>("Exchanging");
        LoggedIn   = AddPlace<Session>("LoggedIn");
        Browsing   = AddTimedPlace<Session>("Browsing");

        AddSubPage(
            new UserPage(Idle, AuthReq, AuthResp, Exchanging, LoggedIn, Browsing),
            "User");
        AddSubPage(
            new AuthSystemPage(Idle, AuthReq, AuthResp, Exchanging, LoggedIn, Browsing),
            "AuthSystem");
    }
}
