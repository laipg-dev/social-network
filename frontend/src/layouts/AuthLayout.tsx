import { Outlet } from 'react-router-dom'
export function AuthLayout() { return <main className="grid min-h-screen place-items-center bg-gradient-to-br from-indigo-50 via-white to-blue-50 p-6"><div className="w-full max-w-lg"><Outlet /></div></main> }
