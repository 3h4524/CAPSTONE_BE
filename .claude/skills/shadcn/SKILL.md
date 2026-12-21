---
name: shadcn
description: shadcn UI component library. MANDATORY for all frontend component work. Use shadcn primitives (Button, Input, Card, Dialog, Table, Form, etc.) as the default. Invoke when: building UI components, forms, dialogs, tables, navigation, or any interactive element.
allowed-tools: Read, Write, Edit, Bash
---

# shadcn UI Components

> shadcn is the MANDATORY component library for ALL frontend work. Do not use alternative
> libraries (Radix direct, MUI, Chakra, custom from-scratch components) unless explicitly justified.

## Core Principle

shadcn provides accessible, unstyled component primitives built on Radix UI + Tailwind CSS.
It is NOT an npm package -- components are copied into your project at `components/ui/`.

## When to Use shadcn

| Scenario | Action |
|----------|--------|
| Any interactive UI element | Use shadcn component |
| Forms with validation | shadcn Form + Input + Label |
| Dialogs/modals | shadcn Dialog |
| Tables | shadcn Table |
| Navigation | shadcn Menubar / NavigationMenu |
| Layout cards | shadcn Card |
| Notifications | shadcn Toast / Alert |
| Custom styled element | Build on shadcn primitive |

## How to Add Components

```bash
npx shadcn@latest add <component-name>
```

Common components: `button`, `input`, `label`, `card`, `dialog`, `table`,
`form`, `select`, `checkbox`, `switch`, `tabs`, `dropdown-menu`,
`tooltip`, `alert`, `toast`, `sheet`, `accordion`, `avatar`, `badge`,
`popover`, `command`, `separator`, `skeleton`, `progress`, `scroll-area`.

If shadcn is not yet initialized in the project, run `npx shadcn@latest init` first.

## MCP Server

The shadcn MCP server (`npx shadcn@latest mcp`) is available for component
discovery, installation, and configuration. Use it to:
- Discover available components and their props
- Add components to the project
- Check component installation status
- List installed components

## Integration with frontend development

1. Design/layout decisions come from `implement-frontend` skill / `system-design` agent
2. Component IMPLEMENTATION uses shadcn primitives
3. Custom styling (colors, spacing overrides) is applied via Tailwind
   className on shadcn components
4. NEVER build from scratch what shadcn provides

## Anti-Patterns

| Don't | Do |
|-------|-----|
| Build custom Button from scratch | Use shadcn Button with className overrides |
| Install MUI/Chakra alongside | Use shadcn exclusively |
| Style with inline CSS | Use Tailwind className on shadcn components |
| Copy shadcn source and modify heavily | Use shadcn as base, extend via className |
| Skip accessibility | shadcn primitives are accessible by default -- preserve this |

## Project Structure

```
components/
├── ui/              # shadcn primitives (auto-generated)
│   ├── button.tsx
│   ├── input.tsx
│   ├── dialog.tsx
│   └── ...
└── <feature>/       # your feature components using ui/
    └── UserCard.tsx # imports from components/ui/
```
