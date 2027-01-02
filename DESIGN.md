# Design system

**Status:** agreed with the owner on 2026-12-26

## Direction

- **For:** a developer with two or more GitHub accounts who needs to know, at a glance, which one is in use, and to change it in one click
- **Feels:** native, quiet, certain
- **Does not feel:** branded, decorative, chatty
- **References:** the Windows 11 volume and network flyouts (size, position, dismissal); the Windows 11 context menu (row rhythm); the Chrome profile menu (a color and an initial for each account)
- **Signature:** the icon is the account's profile picture in a ring of the account's own color, or its initial on that color when there is no picture. When identities disagree, it splits into both colors with an exclamation mark, so the problem is visible without opening anything

## Color

Follows the Windows light or dark setting. Use the role in code, never the raw value.

| Role | Light | Dark | Used for |
| --- | --- | --- | --- |
| `surface` | `#F9F9F9` | `#2C2C2C` | Menu |
| `surface-hover` | `#ECECEC` | `#3A3A3A` | Row under the pointer |
| `field` | `#FFFFFF` | `#1F1F1F` | Text fields |
| `text` | `#1A1A1A` | `#FFFFFF` | Main text |
| `text-muted` | `#5A5A5A` | `#C8C8C8` | Second line of a row, explanations |
| `border` | `#D6D6D6` | `#454545` | Dividers and menu edge |
| `border-control` | `#767676` | `#9A9A9A` | Fields, secondary buttons, switch when off |
| `accent` | `#005FB8` | `#60CDFF` | Main action, switch when on, progress |
| `on-accent` | `#FFFFFF` | `#00263A` | Text on the accent |
| `focus` | `#1A1A1A` | `#FFFFFF` | Focus ring |
| `success` | `#0F6B2F` | `#8FE0A0` | Result of a switch, always in words |
| `danger` | `#B3261E` | `#FFB0A8` | Failures, always in words |

Account colors are the same in both themes, with `#101820` lettering: blue `#4CA6FF` first, amber `#FFC278` second, mint `#8FDDB0` third, pink `#F2A6CE` fourth, then from the start again. An account keeps its color when others are added. Color is never the only signal: the letter and the hover text say the same thing. If two accounts share an initial, the later one uses the first letter that differs, so `jane-dev` is J and `jan3` is 3.

In high-contrast mode, use the Windows system colors instead.

## Type

- **Family:** Segoe UI Variable Text, then Segoe UI, because the app should read as part of Windows. Consolas for the sign-in code only
- **Scale:** 12/16 second lines, 13/18 explanations and fields, 14/20 rows and headings (semibold), 28/36 sign-in code

## Icons

Segoe Fluent Icons, 16 px, in the text color, centered under the account pictures. They always sit beside a label.

## Space, shape, and depth

- **Spacing scale:** 4, 6, 8, 10, 12
- **Layout:** one 320 px menu, 12 px from the screen edge and the taskbar. Account rows 52 px, other rows 36 px
- **Radius:** 8 menu, 5 rows, 4 buttons and fields, a quarter of the size for account badges
- **Elevation:** one shadow, on the menu only, drawn by Windows

## Motion

- **Used for:** the progress ring while switching or waiting for GitHub. Nothing else moves
- With Windows animation effects off, the ring stays still and the words carry the meaning

## Components

| Component | Variants | States checked | Location |
| --- | --- | --- | --- |
| Tray icon | picture, letter, mismatch, no account | 16, 20, 24, 32 px on dark and light taskbars | `tray/Switcher/TrayIcon.cs` |
| Account row | active, other | default, hover, focus, switching, signed out | `tray/Switcher/FlyoutView.cs`, `Styles.xaml` |
| Menu row | action, switch | default, hover, focus, on, off | `tray/Switcher/FlyoutView.cs`, `Styles.xaml` |
| Message | mismatch, failure, first run, GitHub CLI missing, loading | with one or two buttons | `tray/Switcher/FlyoutView.cs`, `Styles.xaml` |
| Button | primary, secondary | default, hover, focus, disabled | `tray/Switcher/FlyoutView.cs`, `Styles.xaml` |
| Text field | none | default, focus, error | `tray/Switcher/FlyoutView.cs`, `Styles.xaml` |

The program file has its own icon, a blue tile in front of an amber one, because it stands for the app and not for an account.

## Voice

- **Tone:** plain and exact. Name the account every time; never say "your account" when there are two
- **Buttons:** say what happens, such as "Use mara-dev for both"
- **Errors:** what went wrong, whether anything changed, and what to do next
- **Empty states:** say how to add the first account

## Avoid

- GitHub's logo as the app icon: it cannot show which account is active, and it is GitHub's trademark
- A separate settings window: everything fits in the menu

## Changes

| Date | Change | Reason |
| --- | --- | --- |
| 2026-12-26 | First version | Agreed from the tray app mockup |
| 2026-12-26 | Added mint and pink, and the rule for shared initials | More than two accounts, and accounts that start with the same letter |
| 2026-12-26 | Profile pictures on the icon and account rows, and Windows icons beside commands | Asked for by the owner. The color ring keeps accounts apart where a picture is hard to read at 16 px |
| 2026-12-26 | Added the loading state and the program file icon | Needed while building |
