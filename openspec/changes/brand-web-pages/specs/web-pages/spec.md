# Spec Delta

## Purpose

Lets people who open a Crewtorch server, an invite link or the end of a sign-in in their browser understand what Crewtorch is and what to do next.

## ADDED Requirements

### Requirement: Home page
The system SHALL show a home page that explains what Crewtorch is for and that a crew is joined through an invite.

#### Scenario: Curious visitor
- **WHEN** somebody opens the address of the server
- **THEN** the page says that a crew can keep playing when the host is offline and that an admin of the crew gives out invites

### Requirement: Nothing about the crews
The pages MUST NOT show names, numbers or the status of the crews, players and worlds on the server.

#### Scenario: Server with crews
- **WHEN** somebody who is not signed in opens the home page of a server with crews
- **THEN** the page is the same as on a server without crews

### Requirement: Picture of how it works
The home and invite pages SHALL show a picture of friends who play through the online game while the Crewtorch server shares only their save.

#### Scenario: Host goes offline
- **WHEN** the friend who hosts goes offline in the picture
- **THEN** the save moves to the server and on to a friend who is online, who then hosts

#### Scenario: Everybody is offline
- **WHEN** all friends in the picture are offline
- **THEN** the save is still shown on the server

#### Scenario: Visitor chooses a friend
- **WHEN** a visitor chooses a friend in the picture on the home page with the mouse or the keyboard
- **THEN** that friend is online and hosts

#### Scenario: Invited visitor
- **WHEN** somebody opens the invite page
- **THEN** the picture has a free place marked as theirs, which never hosts

### Requirement: Considerate motion
The picture SHALL pause while the visitor points at it or uses the keyboard in it, and MUST NOT move for visitors who asked their device for less motion.

#### Scenario: Less motion
- **WHEN** the device of the visitor asks for less motion
- **THEN** the picture stands still and shows a friend hosting while the earlier host is offline

### Requirement: Getting the app
The home and invite pages SHALL offer the app for Windows when the server was built with a source address on GitHub.

#### Scenario: Released server
- **WHEN** the source address of the server is on GitHub
- **THEN** the pages have a button with the Windows logo that opens the releases at that address

#### Scenario: Other source address
- **WHEN** the server has no source address or one that is not on GitHub
- **THEN** there is no such button, and the invite page tells the visitor to ask the person who invited them for the app

### Requirement: Link to the source code
The home and invite pages SHALL link to the source code of exactly the running version when the server has a source address, and show a link with the GitHub icon when that address is on GitHub.

#### Scenario: Released server
- **WHEN** the source address of the server is on GitHub
- **THEN** the page has a link with the GitHub icon to the project and a link to the source code of the running version

#### Scenario: Changed server elsewhere
- **WHEN** the source address is not on GitHub
- **THEN** the page links to the source code there and does not show the GitHub icon

#### Scenario: Build without a source address
- **WHEN** the server has no source address
- **THEN** the page has no link to source code

### Requirement: Invite page
The system SHALL lead an invited visitor from getting the app to copying the invite link.

#### Scenario: Copy the link
- **WHEN** the visitor uses the button to copy the invite link
- **THEN** the whole link with its code is in the clipboard and the button confirms it

#### Scenario: Copying is not possible
- **WHEN** the browser does not allow copying or runs no scripts
- **THEN** the page tells the visitor to copy the link from the address bar

#### Scenario: Link without a code
- **WHEN** the address has no invite code
- **THEN** the page says that the link is not complete and to ask for a new one, and offers nothing to copy

### Requirement: Invite codes stay in the browser
The pages MUST NOT send an invite code to any server, including the one that serves the page.

#### Scenario: Invite is opened and copied
- **WHEN** a visitor opens an invite link and copies it
- **THEN** no request contains the code

### Requirement: Nothing from other sites
The pages MUST NOT load anything from another site, and the browser SHALL be told to refuse it.

#### Scenario: Page is opened
- **WHEN** a browser opens any of the pages
- **THEN** it makes no request to another site until the visitor follows a link

### Requirement: End of a sign-in
The system SHALL end a sign-in in the browser with a page that says whether it worked and what to do next.

#### Scenario: It worked
- **WHEN** the app has received its token
- **THEN** the page says that the player is signed in and can go back to Crewtorch

#### Scenario: It did not work
- **WHEN** the server or the app refuses a sign-in in the browser
- **THEN** a page instead of raw data says that it did not work and how to go on

#### Scenario: Too many attempts
- **WHEN** a browser exceeds the limit for sign-in attempts
- **THEN** the page says to wait a minute

#### Scenario: Other requests
- **WHEN** a request of the app fails at any address that is not opened in a browser
- **THEN** the answer has the same format as before

### Requirement: Impressum
The system SHALL let the owner of the server set their contact details, show them as an Impressum in German and English, and link to it under the name "Impressum" from every page the server shows.

#### Scenario: Own details
- **WHEN** the setting holds a name, an address and a mail address in several lines
- **THEN** the Impressum shows them with their line breaks below the reference to the law, the mail address is a link, and nothing in the setting is run as HTML
- **AND** it says what applies to content of the users, links and copyright

#### Scenario: Existing page
- **WHEN** the setting holds a web address
- **THEN** the link opens that address

#### Scenario: Not set
- **WHEN** the setting is missing or empty
- **THEN** the pages have no such link and the address of the Impressum is not found

#### Scenario: Broken address
- **WHEN** the setting begins like a web address but is not a valid one
- **THEN** the server does not start and names that setting

### Requirement: Privacy policy
The system SHALL show a privacy policy in German and English that says what this server stores, why, for how long, who sees it and what Steam is told, and link to it from every page the server shows once the owner has set an Impressum or something for the policy.

#### Scenario: Only the Impressum is set
- **WHEN** the owner has set an Impressum and nothing for the policy
- **THEN** the policy is there and names the owner from the Impressum as responsible

#### Scenario: Settings of the server
- **WHEN** the owner has changed how long saves are kept or uses the names from Steam
- **THEN** the policy says so with the values of this server

#### Scenario: Additions of the owner
- **WHEN** the setting for the policy holds a text
- **THEN** the policy ends with this text in either language

#### Scenario: Own policy
- **WHEN** the setting for the policy holds a web address
- **THEN** the link opens that address and the server shows no policy of its own

#### Scenario: Nothing is set
- **WHEN** neither an Impressum nor anything for the policy is set
- **THEN** the pages have no link to a policy and its address is not found

### Requirement: Language
All pages SHALL be in one language at a time, German or English, as the browser prefers, and every page except the end of a sign-in SHALL link to itself in the other language.

#### Scenario: German browser
- **WHEN** the browser prefers German to English
- **THEN** every page is in German, including the picture, the footer and the reason why signing in did not work

#### Scenario: Any other browser
- **WHEN** the browser prefers English or names neither of the two
- **THEN** every page is in English

#### Scenario: Language is chosen
- **WHEN** somebody follows the link to the other language and then a link to another page of the server
- **THEN** both are in the chosen language

#### Scenario: Language is chosen for an invite
- **WHEN** an invited visitor follows the link to the other language
- **THEN** the page still has the invite code, and the copied link lets the browser of whoever opens it decide about the language

### Requirement: One look
All pages SHALL share the logo, the browser tab icon, and a light and a dark look that follows the browser.

#### Scenario: Dark browser
- **WHEN** the browser prefers dark pages
- **THEN** the page is dark

#### Scenario: Phone
- **WHEN** a page is opened on a screen that is 360 pixels wide
- **THEN** everything is readable and reachable without scrolling sideways
