#region Copyright
//
// Authors:
//   Stefan Lange
//
// Copyright (c) 2005-2016 empira Software GmbH, Cologne Area (Germany)
//
// http://www.PdfSharp.com
// http://sourceforge.net/projects/pdfsharp
//
// Permission is hereby granted, free of charge, to any person obtaining a
// copy of this software and associated documentation files (the "Software"),
// to deal in the Software without restriction, including without limitation
// the rights to use, copy, modify, merge, publish, distribute, sublicense,
// and/or sell copies of the Software, and to permit persons to whom the
// Software is furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included
// in all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL
// THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
// FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER
// DEALINGS IN THE SOFTWARE.
#endregion

using System;
using System.Collections.Generic;

namespace PdfPinata.Drawing;

/// <summary>
/// Represents a stack of XGraphicsState and XGraphicsContainer objects.
/// </summary>
internal class GraphicsStateStack
{
    public GraphicsStateStack()
    {
        _current = new InternalGraphicsState();
    }

    public int Count => _stack.Count;

    public void Push(InternalGraphicsState state)
    {
        _stack.Push(state);
        state.Pushed();
    }

    public int Restore(InternalGraphicsState state)
    {
        if (!_stack.Contains(state))
            throw new ArgumentException("State not on stack.", nameof(state));
        if (state.Invalid)
            throw new ArgumentException("State already restored.", nameof(state));

        var count = 1;
        var top = _stack.Pop();
        top.Popped();
        while (top != state)
        {
            count++;
            state.Invalid = true;
            top = _stack.Pop();
            top.Popped();
        }
        state.Invalid = true;
        return count;
    }

    public bool HasScope
    {
        get
        {
            foreach (var pushed in _stack)
            {
                if (pushed.IsScopeBoundary)
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// The state of the scope opened last that is still open, or null where none is.
    /// </summary>
    public InternalGraphicsState InnermostScope
    {
        get
        {
            foreach (var pushed in _stack)
            {
                if (pushed.IsScopeBoundary)
                    return pushed;
            }

            return null;
        }
    }

    /// <summary>
    /// Whether a scope opened after the state was pushed is still open, so that restoring the
    /// state would close the scope from underneath. False for a state that is not on the stack,
    /// which <see cref="Restore"/> refuses in its own words.
    /// </summary>
    public bool HasScopeAbove(InternalGraphicsState state)
    {
        var scopeSeen = false;
        foreach (var pushed in _stack)
        {
            if (pushed == state)
                return scopeSeen;
            scopeSeen |= pushed.IsScopeBoundary;
        }

        return false;
    }

    public InternalGraphicsState Current
    {
        get
        {
            return _stack.Count == 0 ? _current : _stack.Peek();
        }
    }

    private readonly InternalGraphicsState _current;

    private readonly Stack<InternalGraphicsState> _stack = new();
}
