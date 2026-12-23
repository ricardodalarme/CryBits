# ADR-082: Accounts and characters are created on the server

**Status:** accepted · 2026-12-22

- Sign-up, login and recovery use the TLS login endpoint, never the game connection.
- A server owner chooses open or closed sign-up (`Server:OpenRegistration`).
- Email is optional. With a mail server, players reset passwords by email. Without one, they
  get recovery codes, and an admin can reset an account.
- The game decides what a new character may choose: name rules, class and look. The server
  checks every choice.
- Sign-up and recovery are rate limited and never reveal whether an account exists.

**Why.** Today only offline mode creates an account, and only the client knows about
character creation. Nobody could join a hosted game.

**Cost.** Storing email addresses brings privacy duties, so players can delete their account.
