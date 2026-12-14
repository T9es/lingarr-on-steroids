/** The last part of a path, for either kind of slash. */
export const fileName = (path: string) => path.split(/[/\\]/).pop()
